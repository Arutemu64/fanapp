import asyncio
from typing import override

from dishka import Provider, Scope, make_async_container

from fanfan.application.interactors.outbox.publish_outbox_events import (
    PublishOutboxEvents,
)
from fanfan.application.ports.outbox_signal import OutboxSignal
from fanfan.presentation.faststream.outbox_relay import OutboxRelay


class _ManualSignal(OutboxSignal):
    def __init__(self) -> None:
        self.notified = asyncio.Event()

    @override
    def arm(self) -> None:
        self.notified.clear()

    @override
    async def wait(self, timeout: float) -> None:
        await asyncio.wait_for(self.notified.wait(), timeout)


async def test_signal_during_a_drain_starts_another_drain_before_the_poll() -> None:
    first_drain_started = asyncio.Event()
    finish_first_drain = asyncio.Event()
    second_drain_started = asyncio.Event()

    async def drain() -> None:
        if first_drain_started.is_set():
            second_drain_started.set()
            return
        first_drain_started.set()
        await finish_first_drain.wait()

    provider = Provider(scope=Scope.REQUEST)
    provider.provide(lambda: drain, provides=PublishOutboxEvents)
    container = make_async_container(provider)
    signal = _ManualSignal()
    relay = OutboxRelay(container, signal, poll_interval=60)

    relay.start()
    try:
        await asyncio.wait_for(first_drain_started.wait(), timeout=2)
        signal.notified.set()
        finish_first_drain.set()

        await asyncio.wait_for(second_drain_started.wait(), timeout=2)
    finally:
        await relay.stop()
        await container.close()
