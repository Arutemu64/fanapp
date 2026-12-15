import pytest
from sqlalchemy import select
from sqlalchemy.orm import selectinload

from fanfan.adapters.db.models import (
    SocialIdentityORM,
    TicketORM,
    UserORM,
    UserPermissionORM,
)
from fanfan.adapters.db.uow import UnitOfWork
from fanfan.core.models.user import User
from fanfan.core.vo.permission import Permission
from fanfan.core.vo.social_identity import SocialProvider

pytestmark = [pytest.mark.asyncio, pytest.mark.integration]


@pytest.mark.parametrize("loaded", [False, True])
async def test_user_delete_removes_owned_rows_and_releases_ticket(
    visitor_with_ticket: User, uow: UnitOfWork, *, loaded: bool
) -> None:
    session = uow.session
    user_id = visitor_with_ticket.id
    session.add_all(
        [
            UserPermissionORM(user_id=user_id, permission=Permission.SYNC_RUN),
            SocialIdentityORM(
                user_id=user_id,
                provider=SocialProvider.VK,
                subject="123",
                provider_user_id=123,
            ),
        ]
    )
    await session.flush()
    ticket_id = await session.scalar(
        select(TicketORM.id).where(TicketORM.used_by_user_id == user_id)
    )
    assert ticket_id is not None
    stmt = select(UserORM).where(UserORM.id == user_id)
    if loaded:
        stmt = stmt.options(
            selectinload(UserORM.ticket),
            selectinload(UserORM.permissions),
            selectinload(UserORM.social_identities),
        )
    user = await session.scalar(stmt)
    assert user is not None
    await session.delete(user)
    await session.flush()

    for model in (SocialIdentityORM, UserPermissionORM):
        assert (
            await session.scalar(select(model.id).where(model.user_id == user_id))
            is None
        )
    ticket = await session.get(TicketORM, ticket_id, populate_existing=True)
    assert ticket is not None
    assert ticket.used_by_user_id is None
