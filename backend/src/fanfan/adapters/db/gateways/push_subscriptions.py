from sqlalchemy import delete, exists, select
from sqlalchemy.ext.asyncio import AsyncSession

from fanfan.adapters.db.constraints import translate_integrity_error
from fanfan.adapters.db.models import PushSubscriptionORM
from fanfan.application.dto.push_subscription import PushSubscriptionDTO
from fanfan.core.exceptions.push_sub import PushSubscriptionAlreadyExists
from fanfan.core.vo.ids import PushSubscriptionId, generate_push_subscription_id
from fanfan.core.vo.user import UserId


def _parse_dto(orm: PushSubscriptionORM) -> PushSubscriptionDTO:
    return PushSubscriptionDTO(
        id=PushSubscriptionId(orm.id),
        user_id=UserId(orm.user_id),
        endpoint=orm.endpoint,
        p256dh=orm.p256dh,
        auth=orm.auth,
    )


class PushSubscriptionGateway:
    def __init__(self, session: AsyncSession) -> None:
        self.session = session

    async def add(
        self, *, user_id: UserId, endpoint: str, p256dh: str, auth: str
    ) -> None:
        with translate_integrity_error(
            {
                "uq_push_subscriptions_endpoint": PushSubscriptionAlreadyExists,
            }
        ):
            self.session.add(
                PushSubscriptionORM(
                    id=generate_push_subscription_id(),
                    user_id=user_id,
                    endpoint=endpoint,
                    p256dh=p256dh,
                    auth=auth,
                )
            )
            await self.session.flush()

    async def get_by_endpoint(self, endpoint: str) -> PushSubscriptionDTO | None:
        stmt = (
            select(PushSubscriptionORM)
            .where(PushSubscriptionORM.endpoint == endpoint)
            .with_for_update()
        )
        push_sub_orm = await self.session.scalar(stmt)
        return _parse_dto(push_sub_orm) if push_sub_orm else None

    async def exists_for_user(self, user_id: UserId, endpoint: str) -> bool:
        stmt = select(
            exists().where(
                PushSubscriptionORM.user_id == user_id,
                PushSubscriptionORM.endpoint == endpoint,
            )
        )
        return bool(await self.session.scalar(stmt))

    async def list_by_user(self, user_id: UserId) -> list[PushSubscriptionDTO]:
        stmt = select(PushSubscriptionORM).where(PushSubscriptionORM.user_id == user_id)
        push_sub_orm = await self.session.scalars(stmt)
        return [_parse_dto(ps) for ps in push_sub_orm]

    async def delete(self, subscription_id: PushSubscriptionId) -> None:
        stmt = delete(PushSubscriptionORM).where(
            PushSubscriptionORM.id == subscription_id
        )
        await self.session.execute(stmt)
