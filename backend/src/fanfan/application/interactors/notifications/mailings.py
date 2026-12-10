import logging
from typing import Annotated

from pydantic import AfterValidator, BaseModel, Field
from pydantic.types import UuidVersion
from pydantic_core import PydanticCustomError

from fanfan.adapters.db.gateways.mailings import MailingGateway
from fanfan.adapters.db.gateways.notifications import NotificationGateway
from fanfan.adapters.db.gateways.users import UserGateway
from fanfan.adapters.db.uow import UnitOfWork
from fanfan.application.commands.notifications import (
    CancelMailingCommand,
    ProcessBroadcastCommand,
)
from fanfan.application.dto.input import InputModel
from fanfan.application.dto.mailing import MailingDTO
from fanfan.application.dto.page import CursorPagination, cut_page
from fanfan.application.services.current_user import CurrentUserProvider
from fanfan.application.services.notification_fan_out import NotificationFanOut
from fanfan.application.services.permissions import PermissionService
from fanfan.core.exceptions.notifications import (
    MailingAlreadyCancelled,
    MailingAlreadyExists,
    MailingNotFound,
)
from fanfan.core.models.mailing import Mailing
from fanfan.core.models.notification import NewNotification
from fanfan.core.vo.ids import MailingId
from fanfan.core.vo.notification import NotificationType, notification_id_for
from fanfan.core.vo.permission import Permission
from fanfan.core.vo.user import UserRole

logger = logging.getLogger(__name__)


BROADCAST_BODY_MAX_LENGTH = 500


def _within_utf16_limit(body: str) -> str:
    utf16_units = len(body.encode("utf-16-le")) // 2
    if utf16_units > BROADCAST_BODY_MAX_LENGTH:
        error_type = "string_too_long"
        message = "String should have at most {max_length} characters"
        context = {"max_length": BROADCAST_BODY_MAX_LENGTH}
        raise PydanticCustomError(error_type, message, context)
    return body


class SendBroadcastInput(InputModel):
    mailing_id: Annotated[
        MailingId,
        UuidVersion(7),
        Field(description="UUIDv7 the client generates once per broadcast form."),
    ]
    body: Annotated[
        str,
        Field(min_length=1, max_length=BROADCAST_BODY_MAX_LENGTH),
        AfterValidator(_within_utf16_limit),
    ]
    roles: list[UserRole] = Field(min_length=1)


class SendBroadcastOutput(BaseModel):
    mailing_id: MailingId


class SendBroadcast:
    def __init__(
        self,
        current_user_provider: CurrentUserProvider,
        user_gateway: UserGateway,
        mailing_gateway: MailingGateway,
        perm_service: PermissionService,
        uow: UnitOfWork,
    ) -> None:
        self.current_user_provider = current_user_provider
        self.user_gateway = user_gateway
        self.mailing_gateway = mailing_gateway
        self.perm_service = perm_service
        self.uow = uow

    async def __call__(self, data: SendBroadcastInput) -> SendBroadcastOutput:
        current_user = await self.current_user_provider.require_user()
        await self.perm_service.ensure(
            user=current_user, permission=Permission.NOTIFICATIONS_SEND
        )

        existing = await self.mailing_gateway.get(data.mailing_id)
        if existing is not None:
            if not existing.is_broadcast(
                by_user_id=current_user.id, body=data.body, roles=data.roles
            ):
                raise MailingAlreadyExists
            logger.info(
                "Broadcast replayed",
                extra={
                    "mailing_id": str(existing.id),
                    "actor_id": str(current_user.id),
                },
            )
            return SendBroadcastOutput(mailing_id=existing.id)

        mailing = Mailing.create(by_user_id=current_user.id, mailing_id=data.mailing_id)
        mailing.queue_broadcast(body=data.body, roles=data.roles)
        await self.mailing_gateway.add(mailing)
        self.uow.enqueue(
            ProcessBroadcastCommand(
                mailing_id=mailing.id, body=data.body, roles=data.roles
            )
        )
        await self.uow.commit()

        logger.info(
            "Broadcast initiated",
            extra={
                "mailing_id": str(mailing.id),
                "actor_id": str(current_user.id),
            },
        )
        return SendBroadcastOutput(mailing_id=mailing.id)


class ProcessBroadcastInput(BaseModel):
    mailing_id: MailingId
    body: str
    roles: list[UserRole]


class ProcessBroadcast:
    def __init__(
        self,
        user_gateway: UserGateway,
        mailing_gateway: MailingGateway,
        uow: UnitOfWork,
        fan_out: NotificationFanOut,
    ) -> None:
        self.user_gateway = user_gateway
        self.mailing_gateway = mailing_gateway
        self.uow = uow
        self.fan_out = fan_out

    async def __call__(self, data: ProcessBroadcastInput) -> None:
        recipient_ids = await self.user_gateway.read_ids_by_roles(*data.roles)
        notifications = [
            NewNotification(
                id=notification_id_for(data.mailing_id, user_id),
                user_id=user_id,
                title="Рассылка от организаторов",
                body=data.body,
                path="/notifications",
                mailing_id=data.mailing_id,
                type=NotificationType.BROADCAST,
            )
            for user_id in recipient_ids
        ]
        try:
            await self.fan_out(notifications, mailing_id=data.mailing_id)
        except MailingAlreadyCancelled:
            logger.info("Broadcast %s was cancelled", data.mailing_id)

    async def abandon(self, mailing_id: MailingId) -> None:
        """Fail the mailing of a fan-out that will not be retried again."""
        await self.uow.rollback()
        mailing = await self.mailing_gateway.get(mailing_id)
        if mailing is None:
            return
        mailing.mark_failed()
        await self.mailing_gateway.save(mailing)
        await self.uow.commit()


class ListBroadcastsInput(BaseModel):
    pagination: CursorPagination


class ListBroadcastsOutput(BaseModel):
    mailings: list[MailingDTO]
    next_cursor: str | None


class ListBroadcasts:
    def __init__(
        self,
        current_user_provider: CurrentUserProvider,
        mailing_gateway: MailingGateway,
        perm_service: PermissionService,
    ) -> None:
        self.current_user_provider = current_user_provider
        self.mailing_gateway = mailing_gateway
        self.perm_service = perm_service

    async def __call__(self, data: ListBroadcastsInput) -> ListBroadcastsOutput:
        current_user = await self.current_user_provider.require_user()
        await self.perm_service.ensure(
            user=current_user, permission=Permission.NOTIFICATIONS_SEND
        )
        rows = await self.mailing_gateway.read_broadcasts(data.pagination)
        mailings, next_cursor = cut_page(rows, data.pagination)
        return ListBroadcastsOutput(mailings=mailings, next_cursor=next_cursor)


class CancelMailingInput(BaseModel):
    mailing_id: MailingId


class CancelMailing:
    def __init__(
        self,
        current_user_provider: CurrentUserProvider,
        mailing_gateway: MailingGateway,
        perm_service: PermissionService,
        uow: UnitOfWork,
    ) -> None:
        self.current_user_provider = current_user_provider
        self.mailing_gateway = mailing_gateway
        self.perm_service = perm_service
        self.uow = uow

    async def __call__(self, data: CancelMailingInput) -> None:
        current_user = await self.current_user_provider.require_user()
        await self.perm_service.ensure(
            user=current_user, permission=Permission.NOTIFICATIONS_SEND
        )

        mailing = await self.mailing_gateway.get(data.mailing_id)
        if mailing is None:
            raise MailingNotFound
        mailing.cancel()
        await self.mailing_gateway.save(mailing)
        self.uow.enqueue(CancelMailingCommand(mailing_id=mailing.id))
        await self.uow.commit()

        logger.info(
            "Mailing cancellation requested",
            extra={
                "mailing_id": str(mailing.id),
                "actor_id": str(current_user.id),
            },
        )


class DeleteMailingNotificationsInput(BaseModel):
    mailing_id: MailingId


class DeleteMailingNotifications:
    def __init__(
        self,
        mailing_gateway: MailingGateway,
        notification_gateway: NotificationGateway,
        uow: UnitOfWork,
    ) -> None:
        self.mailing_gateway = mailing_gateway
        self.notification_gateway = notification_gateway
        self.uow = uow

    async def __call__(self, data: DeleteMailingNotificationsInput) -> None:
        mailing = await self.mailing_gateway.get(data.mailing_id)
        if mailing is not None:
            mailing.confirm_cancelled()
            await self.mailing_gateway.save(mailing)
        await self.notification_gateway.delete_all_by_mailing_id(data.mailing_id)
        await self.uow.commit()
        logger.info(
            "Mailing cancelled and notifications deleted",
            extra={"mailing_id": str(data.mailing_id)},
        )
