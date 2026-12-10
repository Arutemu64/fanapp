from sqlalchemy import select
from sqlalchemy.ext.asyncio import AsyncSession
from sqlalchemy.orm import joinedload

from fanfan.adapters.db.models import FeedbackORM
from fanfan.adapters.db.pagination import rows_after
from fanfan.adapters.db.user_ref import parse_user_ref
from fanfan.application.dto.feedback import FeedbackDTO
from fanfan.application.dto.page import CursorPagination
from fanfan.core.vo.ids import FeedbackId
from fanfan.core.vo.user import UserId


def _parse_dto(orm: FeedbackORM) -> FeedbackDTO:
    return FeedbackDTO(
        id=FeedbackId(orm.id),
        text=orm.text,
        created_at=orm.created_at,
        user=parse_user_ref(orm.user),
    )


class FeedbackGateway:
    def __init__(self, session: AsyncSession) -> None:
        self.session = session

    async def add(self, *, feedback_id: FeedbackId, user_id: UserId, text: str) -> None:
        self.session.add(FeedbackORM(id=feedback_id, user_id=user_id, text=text))
        await self.session.flush()

    async def read_list_feedback(
        self, pagination: CursorPagination
    ) -> list[FeedbackDTO]:
        stmt = (
            select(FeedbackORM)
            .order_by(FeedbackORM.created_at.desc(), FeedbackORM.id.desc())
            .options(joinedload(FeedbackORM.user))
            .limit(pagination.fetch_limit)
        )
        if pagination.after is not None:
            stmt = stmt.where(
                rows_after(FeedbackORM.created_at, FeedbackORM.id, pagination.after)
            )
        feedback = await self.session.scalars(stmt)
        return [_parse_dto(f) for f in feedback]
