import asyncio
import contextlib
from collections.abc import AsyncIterator
from typing import Any, cast

import psycopg
import pytest

from fanfan.adapters.db import outbox_signal
from fanfan.adapters.db.config import DatabaseConfig
from fanfan.adapters.db.outbox_signal import PostgresOutboxSignal

pytestmark = pytest.mark.asyncio


def _signal() -> PostgresOutboxSignal:
    config = DatabaseConfig(url="postgresql+psycopg://u:p@localhost:5432/db")
    return PostgresOutboxSignal(config)


def _notify(signal: PostgresOutboxSignal) -> None:
    signal._event.set()


async def test_wait_returns_immediately_after_a_signal() -> None:
    signal = _signal()
    signal.arm()
    _notify(signal)

    await asyncio.wait_for(signal.wait(60), timeout=1)


async def test_wait_times_out_when_no_signal_arrives() -> None:
    signal = _signal()
    signal.arm()

    loop = asyncio.get_running_loop()
    start = loop.time()
    await signal.wait(0.05)
    assert loop.time() - start >= 0.05


async def test_arm_clears_a_prior_signal() -> None:
    signal = _signal()
    _notify(signal)
    signal.arm()

    loop = asyncio.get_running_loop()
    start = loop.time()
    await signal.wait(0.05)
    assert loop.time() - start >= 0.05


class _FakeListenConnection:
    """Stands in for the LISTEN connection in _hold: notifications, drops and
    probe behaviour are driven by the test instead of a real socket."""

    def __init__(self, *, probe_hangs: bool = False, notifications: int = 0) -> None:
        self.probe_hangs = probe_hangs
        self.pending_notifications = notifications
        self.broken = False
        self.probes = 0
        self.probed_twice = asyncio.Event()

    async def notifies(self, *, timeout: float) -> AsyncIterator[object]:  # noqa: ASYNC109
        while self.pending_notifications:
            self.pending_notifications -= 1
            yield object()
        if self.broken:
            msg = "server closed the connection unexpectedly"
            raise psycopg.OperationalError(msg)
        await asyncio.sleep(timeout)

    async def execute(self, _query: str) -> None:
        self.probes += 1
        if self.probes >= 2:
            self.probed_twice.set()
        if self.probe_hangs:
            await asyncio.Event().wait()


@pytest.fixture
def fast_probe(monkeypatch: pytest.MonkeyPatch) -> None:
    monkeypatch.setattr(outbox_signal, "_HEALTH_CHECK_INTERVAL_SECONDS", 0.01)
    monkeypatch.setattr(outbox_signal, "_HEALTH_CHECK_TIMEOUT_SECONDS", 0.05)


async def test_hold_wakes_the_relay_on_a_notification() -> None:
    signal = _signal()
    signal.arm()
    connection = _FakeListenConnection(notifications=1)
    hold = asyncio.create_task(signal._hold(cast("Any", connection)))
    try:
        await asyncio.wait_for(signal.wait(60), timeout=1)
    finally:
        hold.cancel()
        with contextlib.suppress(asyncio.CancelledError):
            await hold


@pytest.mark.usefixtures("fast_probe")
async def test_hold_raises_when_the_connection_silently_stops_answering() -> None:
    connection = _FakeListenConnection(probe_hangs=True)

    hold = asyncio.create_task(_signal()._hold(cast("Any", connection)))
    try:
        done, _ = await asyncio.wait({hold}, timeout=1)
        assert hold in done, "the listener did not time out its health probe"
        with pytest.raises(TimeoutError):
            hold.result()
    finally:
        if not hold.done():
            hold.cancel()
            with contextlib.suppress(asyncio.CancelledError):
                await hold


@pytest.mark.usefixtures("fast_probe")
async def test_hold_keeps_probing_a_healthy_connection_until_it_drops() -> None:
    connection = _FakeListenConnection()
    hold = asyncio.create_task(_signal()._hold(cast("Any", connection)))

    await asyncio.wait_for(connection.probed_twice.wait(), timeout=1)
    assert not hold.done()

    connection.broken = True
    await asyncio.wait_for(hold, timeout=1)


async def test_reconnect_delay_backs_off_to_the_cap() -> None:
    first = outbox_signal._reconnect_delay(1)
    assert 0.5 <= first <= 1.5
    for failures in (10, 5000):
        delay = outbox_signal._reconnect_delay(failures)
        assert delay == outbox_signal._RECONNECT_MAX_DELAY_SECONDS
