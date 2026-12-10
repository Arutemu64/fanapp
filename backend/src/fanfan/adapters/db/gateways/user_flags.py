from sqlalchemy import delete, select
from sqlalchemy.dialects.postgresql import insert
from sqlalchemy.ext.asyncio import AsyncSession

from fanfan.adapters.db.models import UserFlagORM
from fanfan.core.vo.ids import UserFlagId, generate_user_flag_id
from fanfan.core.vo.user import UserFlagName, UserId


class UserFlagGateway:
    def __init__(self, session: AsyncSession) -> None:
        self.session = session

    async def add(self, *, user_id: UserId, flag_name: UserFlagName) -> None:
        stmt = (
            insert(UserFlagORM)
            .values(id=generate_user_flag_id(), name=flag_name, user_id=user_id)
            .on_conflict_do_nothing(index_elements=["user_id", "name"])
        )
        await self.session.execute(stmt)

    async def get_by_user(
        self, user_id: UserId, flag_name: UserFlagName
    ) -> UserFlagId | None:
        flag_id = await self.session.scalar(
            select(UserFlagORM.id)
            .where(UserFlagORM.user_id == user_id, UserFlagORM.name == flag_name)
            .with_for_update()
        )
        return UserFlagId(flag_id) if flag_id is not None else None

    async def delete(self, flag_id: UserFlagId) -> None:
        await self.session.execute(delete(UserFlagORM).where(UserFlagORM.id == flag_id))
