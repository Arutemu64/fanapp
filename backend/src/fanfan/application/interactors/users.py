import logging

from pydantic import BaseModel

from fanfan.adapters.auth.password_hasher import PasswordHasher
from fanfan.adapters.db.gateways.permissions import UserPermissionGateway
from fanfan.adapters.db.gateways.tickets import TicketGateway
from fanfan.adapters.db.gateways.users import UserGateway
from fanfan.adapters.db.gateways.votes import VoteGateway
from fanfan.adapters.db.uow import UnitOfWork
from fanfan.adapters.profanity.filter import ProfanityFilter
from fanfan.application.dto.page import CursorPagination, cut_page
from fanfan.application.dto.user import UserDetailsDTO, UserListFilter, UserListItemDTO
from fanfan.application.services.current_user import CurrentUserProvider
from fanfan.application.services.permissions import PermissionService
from fanfan.core.exceptions.users import (
    CannotChangeOwnAccess,
    PermissionNotAssignable,
    UsernameProfanity,
    UserNotFound,
)
from fanfan.core.models.user import User
from fanfan.core.vo.fields import PASSWORD_FIELD, USERNAME_FIELD
from fanfan.core.vo.permission import Permission
from fanfan.core.vo.user import UserId, Username, UserRole, generate_user_id

logger = logging.getLogger(__name__)


class CreateUserInput(BaseModel):
    username: str = USERNAME_FIELD
    password: str = PASSWORD_FIELD
    role: UserRole


class CreateUser:
    """Create a user with a username and password.

    Deliberately unguarded, like GrantPermission: this is the bootstrap primitive
    that seeds the first organizer account before any permission exists to gate it,
    so it cannot require one without a chicken-and-egg. It is reachable only from
    the operator CLI, where shell access to the server is already the trust
    boundary. A future guarded caller (e.g. a web admin screen) must gate its own
    entry point rather than relying on a check here.
    """

    def __init__(
        self,
        user_gateway: UserGateway,
        password_hasher: PasswordHasher,
        profanity_filter: ProfanityFilter,
        uow: UnitOfWork,
    ) -> None:
        self.user_gateway = user_gateway
        self.password_hasher = password_hasher
        self.profanity_filter = profanity_filter
        self.uow = uow

    async def __call__(self, data: CreateUserInput) -> User:
        if self.profanity_filter.contains_profanity(data.username):
            raise UsernameProfanity

        hashed_password = await self.password_hasher.hash(data.password)
        user = User.create(
            id=generate_user_id(),
            username=Username(data.username),
            hashed_password=hashed_password,
            role=data.role,
        )
        await self.user_gateway.add(user)
        await self.uow.commit()
        logger.info(
            "User created",
            extra={"user_id": str(user.id), "role": user.role},
        )
        return user


class GetUserInput(BaseModel):
    user_id: UserId


class GetUser:
    """Organizer view of one user: profile basics and linked external accounts."""

    def __init__(
        self,
        user_gateway: UserGateway,
        current_user_provider: CurrentUserProvider,
        perm_service: PermissionService,
    ) -> None:
        self.user_gateway = user_gateway
        self.current_user_provider = current_user_provider
        self.perm_service = perm_service

    async def __call__(self, data: GetUserInput) -> UserDetailsDTO:
        current_user = await self.current_user_provider.require_user()
        await self.perm_service.ensure(
            user=current_user, permission=Permission.USERS_READ
        )

        details = await self.user_gateway.read_user_details(data.user_id)
        if details is None:
            raise UserNotFound
        return details


class ListUsersInput(BaseModel):
    pagination: CursorPagination
    user_filter: UserListFilter = UserListFilter()


class ListUsersOutput(BaseModel):
    users: list[UserListItemDTO]
    total: int
    next_cursor: str | None


class ListUsers:
    """Newest-first, filterable directory of all users for organizers."""

    def __init__(
        self,
        user_gateway: UserGateway,
        current_user_provider: CurrentUserProvider,
        perm_service: PermissionService,
    ) -> None:
        self.user_gateway = user_gateway
        self.current_user_provider = current_user_provider
        self.perm_service = perm_service

    async def __call__(self, data: ListUsersInput) -> ListUsersOutput:
        current_user = await self.current_user_provider.require_user()
        await self.perm_service.ensure(
            user=current_user, permission=Permission.USERS_READ
        )

        rows = await self.user_gateway.read_users_page(
            pagination=data.pagination, user_filter=data.user_filter
        )
        users, next_cursor = cut_page(rows, data.pagination)
        total = await self.user_gateway.count_users(user_filter=data.user_filter)
        return ListUsersOutput(users=users, total=total, next_cursor=next_cursor)


class SetUserRoleInput(BaseModel):
    user_id: UserId
    role: UserRole


class SetUserRole:
    """An organizer changes another user's role (users:manage).

    The role only decides which sections a user sees; every organizer action
    stays behind its own permission, so this cannot grant one.
    """

    def __init__(
        self,
        user_gateway: UserGateway,
        current_user_provider: CurrentUserProvider,
        perm_service: PermissionService,
        uow: UnitOfWork,
    ) -> None:
        self.user_gateway = user_gateway
        self.current_user_provider = current_user_provider
        self.perm_service = perm_service
        self.uow = uow

    async def __call__(self, data: SetUserRoleInput) -> None:
        current_user = await self.current_user_provider.require_user()
        await self.perm_service.ensure(
            user=current_user, permission=Permission.USERS_MANAGE
        )
        if data.user_id == current_user.id:
            raise CannotChangeOwnAccess

        user = await self.user_gateway.get_by_id(data.user_id, lock=True)
        if user is None:
            raise UserNotFound
        previous_role = user.role
        user.set_role(data.role)
        await self.user_gateway.save(user)
        await self.uow.commit()
        logger.info(
            "User role changed",
            extra={
                "user_id": str(user.id),
                "actor_id": str(current_user.id),
                "previous_role": previous_role,
                "role": data.role,
            },
        )


class SetUserPermissionInput(BaseModel):
    user_id: UserId
    permission: Permission
    granted: bool


class SetUserPermission:
    """A superuser grants or revokes one permission of another user.

    Gated on "*" rather than users:manage: whoever may hand out permissions can
    hand themselves any of them through a second account, so only someone who
    already holds them all gets the switch. Idempotent either way.
    """

    def __init__(
        self,
        user_gateway: UserGateway,
        perm_gateway: UserPermissionGateway,
        current_user_provider: CurrentUserProvider,
        perm_service: PermissionService,
        uow: UnitOfWork,
    ) -> None:
        self.user_gateway = user_gateway
        self.perm_gateway = perm_gateway
        self.current_user_provider = current_user_provider
        self.perm_service = perm_service
        self.uow = uow

    async def __call__(self, data: SetUserPermissionInput) -> None:
        current_user = await self.current_user_provider.require_user()
        await self.perm_service.ensure(
            user=current_user, permission=Permission.WILDCARD
        )
        if data.permission is Permission.WILDCARD:
            raise PermissionNotAssignable
        if data.user_id == current_user.id:
            raise CannotChangeOwnAccess

        # Serialize grant changes for this user so retries stay idempotent.
        user = await self.user_gateway.get_by_id(data.user_id, lock=True)
        if user is None:
            raise UserNotFound

        existing = await self.perm_gateway.get_grant_id(
            user_id=user.id, permission=data.permission
        )
        if data.granted and existing is None:
            await self.perm_gateway.add(permission=data.permission, user_id=user.id)
        elif not data.granted and existing is not None:
            await self.perm_gateway.delete(existing)
        else:
            return

        await self.uow.commit()
        logger.info(
            "Permission granted" if data.granted else "Permission revoked",
            extra={
                "user_id": str(user.id),
                "actor_id": str(current_user.id),
                "permission": data.permission,
            },
        )


class UnlinkUserTicketInput(BaseModel):
    user_id: UserId


class UnlinkUserTicket:
    """An organizer takes a ticket off a user (users:manage).

    The ticket is freed for linking again. A ticket is what entitles a vote, so
    the user's votes go with it, whenever it happens — they leave the tally and
    the prize-draw pool. The role stays as it is: it may have been set by hand
    since the ticket was linked, so the organizer changes it separately if it
    should go too. Idempotent: with no ticket left there is nothing to free.
    """

    def __init__(
        self,
        ticket_gateway: TicketGateway,
        vote_gateway: VoteGateway,
        current_user_provider: CurrentUserProvider,
        perm_service: PermissionService,
        uow: UnitOfWork,
    ) -> None:
        self.ticket_gateway = ticket_gateway
        self.vote_gateway = vote_gateway
        self.current_user_provider = current_user_provider
        self.perm_service = perm_service
        self.uow = uow

    async def __call__(self, data: UnlinkUserTicketInput) -> None:
        current_user = await self.current_user_provider.require_user()
        await self.perm_service.ensure(
            user=current_user, permission=Permission.USERS_MANAGE
        )

        ticket = await self.ticket_gateway.get_by_user_id(data.user_id)
        if ticket is not None:
            ticket.release()
            await self.ticket_gateway.save(ticket)
        await self.vote_gateway.delete_all_by_user(data.user_id)
        await self.uow.commit()
        logger.info(
            "Ticket unlinked",
            extra={"user_id": str(data.user_id), "actor_id": str(current_user.id)},
        )
