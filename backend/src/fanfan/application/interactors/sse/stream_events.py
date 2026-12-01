import logging
from collections.abc import AsyncGenerator
from datetime import UTC, datetime
from uuid import uuid4

from fanfan.application.dto.realtime import SSEEventName, SSEMessage
from fanfan.application.ports.realtime_gateway import RealtimeGateway
from fanfan.application.services.current_user import CurrentUserProvider

logger = logging.getLogger(__name__)


class StreamEvents:
    def __init__(
        self,
        realtime_gateway: RealtimeGateway,
        current_user_provider: CurrentUserProvider,
    ) -> None:
        self.realtime_gateway = realtime_gateway
        self.current_user_provider = current_user_provider

    async def __call__(self) -> AsyncGenerator[SSEMessage]:
        user_id = await self.current_user_provider.get_user_id()
        async with self.realtime_gateway.subscribe(user_id=user_id) as messages:
            connection_id = uuid4().hex
            authenticated = user_id is not None
            logger.info(
                "SSE handshake sent",
                extra={"connection_id": connection_id, "authenticated": authenticated},
            )
            yield SSEMessage(
                event_name=SSEEventName.CONNECTION_ESTABLISHED,
                data={
                    "server_time": datetime.now(UTC).isoformat(),
                    "authenticated": authenticated,
                    "connection_id": connection_id,
                },
            )

            async for message in messages:
                yield message
