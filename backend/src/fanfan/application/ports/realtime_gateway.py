from collections.abc import AsyncIterator
from contextlib import AbstractAsyncContextManager
from typing import Protocol

from fanfan.application.dto.realtime import Invalidation, SSEMessage
from fanfan.core.vo.user import UserId


class RealtimeGateway(Protocol):
    async def invalidate(self, event: Invalidation) -> None: ...

    def subscribe(
        self, user_id: UserId | None = None
    ) -> AbstractAsyncContextManager[AsyncIterator[SSEMessage]]:
        """Enter once the subscription is ready to receive live messages."""
        ...
