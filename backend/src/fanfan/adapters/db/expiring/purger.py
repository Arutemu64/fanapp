from typing import Any, cast

from sqlalchemy import CursorResult, delete, func

from fanfan.adapters.db.expiring.sessions import ExpiringSessionFactory
from fanfan.adapters.db.models import (
    AuthCodeORM,
    AuthSessionORM,
    CooldownORM,
    RateLimitORM,
)

_TABLES = (AuthSessionORM, AuthCodeORM, RateLimitORM, CooldownORM)


class ExpiredStateStore:
    def __init__(self, sessions: ExpiringSessionFactory) -> None:
        self.sessions = sessions

    async def purge_expired(self) -> int:
        deleted = 0
        async with self.sessions.begin() as session:
            for table in _TABLES:
                result = await session.execute(
                    delete(table).where(table.expires_at <= func.now())
                )
                deleted += cast("CursorResult[Any]", result).rowcount
        return deleted
