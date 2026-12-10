from sqlalchemy import delete, select
from sqlalchemy.ext.asyncio import AsyncSession

from fanfan.adapters.db.models.permission import UserPermissionORM
from fanfan.core.vo.permission import (
    Permission,
    UserPermissionId,
    generate_user_permission_id,
)
from fanfan.core.vo.user import UserId


class UserPermissionGateway:
    def __init__(self, session: AsyncSession) -> None:
        self.session = session

    async def add(self, *, user_id: UserId, permission: Permission) -> None:
        self.session.add(
            UserPermissionORM(
                id=generate_user_permission_id(), user_id=user_id, permission=permission
            )
        )
        await self.session.flush()

    async def delete(self, grant_id: UserPermissionId) -> None:
        await self.session.execute(
            delete(UserPermissionORM).where(UserPermissionORM.id == grant_id)
        )
        await self.session.flush()

    async def get_grant_id(
        self, user_id: UserId, permission: Permission
    ) -> UserPermissionId | None:
        grant_id = await self.session.scalar(
            select(UserPermissionORM.id).where(
                UserPermissionORM.user_id == user_id,
                UserPermissionORM.permission == permission,
            )
        )
        return UserPermissionId(grant_id) if grant_id is not None else None

    async def list_for_user(self, user_id: UserId) -> list[Permission]:
        permissions = await self.session.scalars(
            select(UserPermissionORM.permission)
            .where(UserPermissionORM.user_id == user_id)
            .order_by(UserPermissionORM.permission)
        )
        return [Permission(permission) for permission in permissions]
