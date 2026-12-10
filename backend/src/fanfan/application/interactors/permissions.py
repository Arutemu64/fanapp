import logging

from fanfan.adapters.db.gateways.permissions import UserPermissionGateway
from fanfan.adapters.db.gateways.users import UserGateway
from fanfan.adapters.db.uow import UnitOfWork
from fanfan.core.exceptions.users import UserNotFound
from fanfan.core.vo.permission import Permission

logger = logging.getLogger(__name__)


class GrantPermission:
    """Grant one permission to a user by username.

    Deliberately unguarded: this is the bootstrap primitive that seeds the very
    first organizer's permissions, so it cannot itself require a permission
    without a chicken-and-egg. It is reachable only from the operator CLI, where
    shell access to the server is already the trust boundary. A future guarded
    caller (e.g. a web admin screen) must gate its own entry point rather than
    relying on a check here.
    """

    def __init__(
        self,
        user_gateway: UserGateway,
        perm_gateway: UserPermissionGateway,
        uow: UnitOfWork,
    ) -> None:
        self.user_gateway = user_gateway
        self.perm_gateway = perm_gateway
        self.uow = uow

    async def __call__(self, username: str, permission: Permission) -> bool:
        """Return True if the grant was added, False if the user already had it."""
        user = await self.user_gateway.get_by_username(username, lock=True)
        if user is None:
            raise UserNotFound

        existing = await self.perm_gateway.get_grant_id(
            user_id=user.id, permission=permission
        )
        if existing is not None:
            return False

        await self.perm_gateway.add(permission=permission, user_id=user.id)
        await self.uow.commit()
        logger.info(
            "Permission granted",
            extra={"user_id": str(user.id), "permission": permission},
        )
        return True


class ListUserPermissions:
    """List the permissions currently granted to a user by username."""

    def __init__(
        self,
        user_gateway: UserGateway,
        perm_gateway: UserPermissionGateway,
    ) -> None:
        self.user_gateway = user_gateway
        self.perm_gateway = perm_gateway

    async def __call__(self, username: str) -> list[Permission]:
        user = await self.user_gateway.get_by_username(username, lock=True)
        if user is None:
            raise UserNotFound

        return await self.perm_gateway.list_for_user(user.id)


class RevokePermission:
    """Revoke one permission from a user by username.

    Unguarded for the same bootstrap reason as GrantPermission — the operator
    CLI is the only caller and shell access is the trust boundary.
    """

    def __init__(
        self,
        user_gateway: UserGateway,
        perm_gateway: UserPermissionGateway,
        uow: UnitOfWork,
    ) -> None:
        self.user_gateway = user_gateway
        self.perm_gateway = perm_gateway
        self.uow = uow

    async def __call__(self, username: str, permission: Permission) -> bool:
        """Return True if a grant was removed, False if the user did not have it."""
        user = await self.user_gateway.get_by_username(username)
        if user is None:
            raise UserNotFound

        existing = await self.perm_gateway.get_grant_id(
            user_id=user.id, permission=permission
        )
        if existing is None:
            return False

        await self.perm_gateway.delete(existing)
        await self.uow.commit()
        logger.info(
            "Permission revoked",
            extra={"user_id": str(user.id), "permission": permission},
        )
        return True
