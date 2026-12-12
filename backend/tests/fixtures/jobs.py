from dataclasses import dataclass
from itertools import starmap
from typing import Any

from sqlalchemy import text
from sqlalchemy.ext.asyncio import AsyncSession


@dataclass(frozen=True)
class QueuedJob:
    subject: str
    payload: dict[str, Any]


class QueuedJobs:
    def __init__(self, session: AsyncSession) -> None:
        self.session = session

    async def pending(self, limit: int) -> list[QueuedJob]:
        rows = await self.session.execute(
            text(
                """SELECT task_name,args->'payload' FROM jobstore.procrastinate_jobs
                 WHERE status='todo' ORDER BY id LIMIT :limit"""
            ),
            {"limit": limit},
        )
        return list(starmap(QueuedJob, rows))
