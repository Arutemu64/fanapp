import logging
from datetime import UTC, datetime

from pydantic import BaseModel, Field

from fanfan.adapters.db.gateways.notifications import NotificationGateway
from fanfan.adapters.db.uow import UnitOfWork
from fanfan.application.dto.input import InputModel
from fanfan.application.dto.notification import NotificationDTO
from fanfan.application.dto.page import CursorPagination, cut_page
from fanfan.application.interactors.notifications.delivery import NotificationConfig
from fanfan.application.services.current_user import CurrentUserProvider
from fanfan.core.vo.notification import NotificationId

logger = logging.getLogger(__name__)


class ListUserNotificationsInput(BaseModel):
    pagination: CursorPagination


class ListUserNotificationsOutput(BaseModel):
    notifications: list[NotificationDTO]
    next_cursor: str | None


class ListUserNotifications:
    def __init__(
        self,
        notification_gateway: NotificationGateway,
        current_user_provider: CurrentUserProvider,
    ) -> None:
        self.notification_gateway = notification_gateway
        self.current_user_provider = current_user_provider

    async def __call__(
        self, data: ListUserNotificationsInput
    ) -> ListUserNotificationsOutput:
        current_user_id = await self.current_user_provider.require_user_id()

        rows = await self.notification_gateway.read_list_user_notifications(
            user_id=current_user_id,
            pagination=data.pagination,
        )
        notifications, next_cursor = cut_page(rows, data.pagination)
        return ListUserNotificationsOutput(
            notifications=notifications, next_cursor=next_cursor
        )


class UnreadNotificationsCountOutput(BaseModel):
    count: int


class GetUnreadNotificationsCount:
    def __init__(
        self,
        notification_gateway: NotificationGateway,
        current_user_provider: CurrentUserProvider,
    ) -> None:
        self.notification_gateway = notification_gateway
        self.current_user_provider = current_user_provider

    async def __call__(self) -> UnreadNotificationsCountOutput:
        current_user_id = await self.current_user_provider.require_user_id()
        count = await self.notification_gateway.count_unread_for_user(
            user_id=current_user_id,
        )
        return UnreadNotificationsCountOutput(count=count)


class MarkNotificationsReadInput(InputModel):
    notification_ids: list[NotificationId] = Field(max_length=500)


class MarkNotificationsRead:
    def __init__(
        self,
        notifications_gateway: NotificationGateway,
        current_user_provider: CurrentUserProvider,
        uow: UnitOfWork,
    ) -> None:
        self.notifications_gateway = notifications_gateway
        self.current_user_provider = current_user_provider
        self.uow = uow

    async def __call__(self, data: MarkNotificationsReadInput) -> None:
        if not data.notification_ids:
            return
        current_user_id = await self.current_user_provider.require_user_id()
        timestamp = datetime.now(UTC)
        await self.notifications_gateway.mark_read_for_user(
            user_id=current_user_id,
            notification_ids=data.notification_ids,
            timestamp=timestamp,
        )
        await self.uow.commit()


class MarkAllRead:
    def __init__(
        self,
        notifications_gateway: NotificationGateway,
        current_user_provider: CurrentUserProvider,
        uow: UnitOfWork,
    ) -> None:
        self.notifications_gateway = notifications_gateway
        self.current_user_provider = current_user_provider
        self.uow = uow

    async def __call__(self) -> None:
        current_user_id = await self.current_user_provider.require_user_id()
        timestamp = datetime.now(UTC)
        await self.notifications_gateway.mark_all_read_for_user(
            user_id=current_user_id,
            timestamp=timestamp,
        )
        await self.uow.commit()


class PurgeNotifications:
    """Retention job: drop notifications older than the configured age."""

    def __init__(
        self,
        notification_gateway: NotificationGateway,
        uow: UnitOfWork,
        config: NotificationConfig,
    ) -> None:
        self.notification_gateway = notification_gateway
        self.uow = uow
        self.config = config

    async def __call__(self) -> None:
        deleted = await self.notification_gateway.delete_created_before(
            self.config.retention_days
        )
        await self.uow.commit()
        logger.info(
            "Notification retention purged old notifications",
            extra={"notification_count": deleted},
        )
