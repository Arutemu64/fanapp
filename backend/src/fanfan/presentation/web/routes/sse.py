import asyncio
import contextlib
import logging
from collections.abc import AsyncGenerator, AsyncIterable

from dishka import FromDishka
from dishka.integrations.fastapi import inject
from fastapi import APIRouter
from fastapi.sse import EventSourceResponse, ServerSentEvent

from fanfan.application.dto.realtime import SSEEventName, SSEMessage
from fanfan.application.interactors.sse import StreamEvents

sse_router = APIRouter(tags=["SSE"])
logger = logging.getLogger(__name__)

HEARTBEAT_INTERVAL_SECONDS = 15


def _to_sse(message: SSEMessage) -> ServerSentEvent:
    return ServerSentEvent(event=message.event_name, data=message.data)


async def _stream_with_heartbeat(
    source: AsyncGenerator[SSEMessage],
    heartbeat_interval: float,
) -> AsyncGenerator[ServerSentEvent]:
    """Keep one read pending across heartbeats, applying backpressure."""

    async def read() -> SSEMessage | None:
        return await anext(source, None)

    pending = asyncio.create_task(read())
    try:
        while True:
            ready, _ = await asyncio.wait({pending}, timeout=heartbeat_interval)
            if not ready:
                yield _to_sse(SSEMessage(event_name=SSEEventName.PING))
                continue
            message = pending.result()
            if message is None:
                return
            yield _to_sse(message)
            pending = asyncio.create_task(read())
    finally:
        pending.cancel()
        with contextlib.suppress(asyncio.CancelledError):
            await pending
        await source.aclose()


@sse_router.get(
    "/events",
    summary="Stream events via SSE",
    description=(
        "Opens a Server-Sent Events connection to receive real-time event updates."
    ),
    response_class=EventSourceResponse,
    responses={
        200: {"description": "SSE stream established. Returns text/event-stream."},
    },
)
@inject
async def stream_events(
    interactor: FromDishka[StreamEvents],
) -> AsyncIterable[ServerSentEvent]:
    async with contextlib.aclosing(
        _stream_with_heartbeat(interactor(), HEARTBEAT_INTERVAL_SECONDS)
    ) as stream:
        async for event in stream:
            yield event
