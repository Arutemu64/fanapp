import asyncio
from collections.abc import AsyncIterator, Awaitable, Callable
from contextlib import aclosing
from typing import Any, cast
from unittest.mock import Mock
from uuid import uuid4

import pytest
from nats.errors import ConnectionReconnectingError

from fanfan.adapters.nats.factory import NATSClient
from fanfan.adapters.nats.realtime_gateway import NatsRealtimeGateway
from fanfan.application.dto.realtime import SSEEventName, SSEMessage
from fanfan.application.interactors.sse.stream_events import StreamEvents
from fanfan.application.services.current_user import CurrentUserProvider
from fanfan.core.vo.user import UserId

pytestmark = pytest.mark.asyncio

type Handler = Callable[[Any], Awaitable[None]]


class StubMsg:
    def __init__(self, payload: bytes) -> None:
        self.data = payload


class StubSubscription:
    def __init__(self, nc: StubNatsClient, subject: str) -> None:
        self.nc = nc
        self.subject = subject

    async def unsubscribe(self) -> None:
        del self.nc.handlers[self.subject]
        self.nc.ready_subjects.discard(self.subject)


class StubNatsClient:
    """Keeps one handler per subject and delivers messages to it directly."""

    def __init__(self) -> None:
        self.handlers: dict[str, Handler] = {}
        self.ready_subjects: set[str] = set()
        self.subscribe_calls: list[str] = []
        self.published: list[tuple[str, bytes]] = []
        self.is_reconnecting = False

    async def subscribe(self, subject: str, cb: Handler) -> StubSubscription:
        self.subscribe_calls.append(subject)
        self.handlers[subject] = cb
        return StubSubscription(self, subject)

    async def publish(self, subject: str, payload: bytes) -> None:
        self.published.append((subject, payload))

    async def flush(self) -> None:
        if not self.is_reconnecting:
            self.ready_subjects = set(self.handlers)

    async def deliver(self, subject: str, payload: bytes) -> None:
        assert subject in self.ready_subjects
        await self.handlers[subject](StubMsg(payload))


def _gateway(nc: StubNatsClient) -> NatsRealtimeGateway:
    return NatsRealtimeGateway(nc=cast("NATSClient", nc))


async def _next(stream: AsyncIterator[SSEMessage]) -> SSEMessage:
    return await asyncio.wait_for(anext(stream), timeout=1)


async def test_handshake_confirms_subscriptions_before_clients_can_refetch() -> None:
    nc = StubNatsClient()
    user_id = UserId(uuid4())
    current_user_provider = Mock(spec=CurrentUserProvider)
    current_user_provider.get_user_id.return_value = user_id
    stream_events = StreamEvents(_gateway(nc), current_user_provider)
    user_subject = f"sse.user.{user_id}.*"

    async with aclosing(stream_events()) as stream:
        handshake = await _next(stream)
        assert handshake.event_name == SSEEventName.CONNECTION_ESTABLISHED
        assert handshake.data["authenticated"] is True
        assert nc.ready_subjects == {"sse.broadcast.*", user_subject}

        await nc.deliver(user_subject, b'{"event_name":"notification_created"}')
        assert (await _next(stream)).event_name == SSEEventName.NOTIFICATION_CREATED

    assert user_subject not in nc.handlers


async def test_reconnecting_broker_cleans_up_failed_subscription_before_retry() -> None:
    nc = StubNatsClient()
    nc.is_reconnecting = True
    gateway = _gateway(nc)
    user_id = UserId(uuid4())
    user_subject = f"sse.user.{user_id}.*"

    with pytest.raises(ConnectionReconnectingError):
        async with gateway.subscribe(user_id=user_id):
            pytest.fail("a subscription must wait for the broker")

    assert user_subject not in nc.handlers

    nc.is_reconnecting = False
    async with gateway.subscribe(user_id=user_id) as stream:
        await nc.deliver(user_subject, b'{"event_name":"notification_created"}')
        assert (await _next(stream)).event_name == SSEEventName.NOTIFICATION_CREATED


async def test_broadcast_reaches_every_stream_through_one_subscription() -> None:
    nc = StubNatsClient()
    gateway = _gateway(nc)
    async with (
        gateway.subscribe() as first,
        gateway.subscribe(UserId(uuid4())) as second,
    ):
        await nc.deliver("sse.broadcast.*", b'{"event_name":"schedule_updated"}')

        assert (await _next(first)).event_name == SSEEventName.SCHEDULE_UPDATED
        assert (await _next(second)).event_name == SSEEventName.SCHEDULE_UPDATED
        assert nc.subscribe_calls.count("sse.broadcast.*") == 1


async def test_closed_stream_stops_receiving_and_drops_its_user_subscription() -> None:
    nc = StubNatsClient()
    gateway = _gateway(nc)
    user_id = UserId(uuid4())
    async with gateway.subscribe(user_id) as stream:
        await nc.deliver(
            f"sse.user.{user_id}.*",
            b'{"event_name":"notification_created"}',
        )
        assert (await _next(stream)).event_name == SSEEventName.NOTIFICATION_CREATED

    assert f"sse.user.{user_id}.*" not in nc.handlers
    assert "sse.broadcast.*" in nc.handlers
    await nc.deliver("sse.broadcast.*", b'{"event_name":"schedule_updated"}')


async def test_published_notification_data_reaches_subscriber() -> None:
    nc = StubNatsClient()
    gateway = _gateway(nc)
    message = SSEMessage(
        event_name=SSEEventName.NOTIFICATION_CREATED,
        data={"notification": {"id": 42, "title": "Напоминание"}},
    )
    async with gateway.subscribe() as stream:
        await gateway.publish(message)
        [(subject, payload)] = nc.published
        assert subject == "sse.broadcast.notification_created"
        assert isinstance(payload, bytes)
        await nc.deliver("sse.broadcast.*", payload)

        assert await _next(stream) == message
