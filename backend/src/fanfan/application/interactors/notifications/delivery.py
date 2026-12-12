import logging
from dataclasses import dataclass
from datetime import UTC, datetime

from pydantic import BaseModel

from fanfan.adapters.db.expiring.cooldown import Cooldown
from fanfan.adapters.db.gateways.mailings import MailingGateway
from fanfan.adapters.db.gateways.notifications import NotificationGateway
from fanfan.adapters.db.gateways.users import UserGateway
from fanfan.adapters.db.uow import UnitOfWork
from fanfan.application.commands.notifications import CreateNotificationCommand
from fanfan.application.ports.notifier import (
    PushNotifierPort,
    TelegramNotifierPort,
    VkNotifierPort,
)
from fanfan.application.services.current_user import CurrentUserProvider
from fanfan.application.services.notification_fan_out import NotificationFanOut
from fanfan.application.services.permissions import PermissionService
from fanfan.core.exceptions.notifications import (
    MailingNotFound,
    NotificationExpired,
    NotificationNotFound,
    NotificationSuperseded,
    TestNotificationTooFast,
    UserNotReachable,
    UserRevokedChannel,
)
from fanfan.core.exceptions.rate_limit import CooldownActive
from fanfan.core.exceptions.users import UserNotFound
from fanfan.core.models.notification import NewNotification, Notification
from fanfan.core.models.user import UserSettings
from fanfan.core.vo.ids import PushSubscriptionId
from fanfan.core.vo.notification import (
    NotificationId,
    NotificationType,
    generate_notification_id,
)
from fanfan.core.vo.permission import Permission
from fanfan.core.vo.social_identity import SocialProvider
from fanfan.core.vo.user import UserId

logger = logging.getLogger(__name__)


class NotificationConfig(BaseModel):
    """Retention policy for stored notifications (application policy).

    Lives in the application layer because the retention interactor consumes it;
    main/presentation populate it from env and inject it.
    """

    retention_days: int = 30


class CreateNotificationInput(BaseModel):
    notification: NewNotification


class CreateNotification:
    """Handles one CreateNotificationCommand: a fan-out of a single recipient.

    Mailing-less only: a mailing's notifications go through its own fan-out,
    which is what finishes it.
    """

    def __init__(self, fan_out: NotificationFanOut) -> None:
        self.fan_out = fan_out

    async def __call__(self, data: CreateNotificationInput) -> None:
        await self.fan_out([data.notification])


class SendNotificationInput(BaseModel):
    device_id: PushSubscriptionId | None = None
    notification_id: NotificationId


class SendNotification:
    def __init__(
        self,
        mailing_gateway: MailingGateway,
        notification_gateway: NotificationGateway,
        user_gateway: UserGateway,
        tg_notifier: TelegramNotifierPort,
        push_notifier: PushNotifierPort,
        vk_notifier: VkNotifierPort,
        uow: UnitOfWork,
    ) -> None:
        self.mailing_gateway = mailing_gateway
        self.notification_gateway = notification_gateway
        self.user_gateway = user_gateway
        self.tg_notifier = tg_notifier
        self.push_notifier = push_notifier
        self.vk_notifier = vk_notifier
        self.uow = uow

    async def _get_notification(self, data: SendNotificationInput) -> Notification:
        notification = await self.notification_gateway.get(
            data.notification_id, lock=False
        )
        if notification is None:
            raise NotificationNotFound
        if notification.is_stale(datetime.now(UTC)):
            raise NotificationExpired
        if notification.type.is_replaced_by_later and (
            await self.notification_gateway.is_superseded(notification)
        ):
            raise NotificationSuperseded
        if notification.mailing_id:
            mailing = await self.mailing_gateway.get(
                notification.mailing_id, lock=False
            )
            if mailing is None:
                raise MailingNotFound
            mailing.ensure_active()
        return notification

    async def _get_user_settings(self, user_id: UserId) -> UserSettings:
        user = await self.user_gateway.get_by_id(user_id)
        if user is None:
            raise UserNotReachable
        return user.settings

    async def _end_read_transaction(self) -> None:
        await self.uow.commit()

    async def send_notification_to_telegram(self, data: SendNotificationInput) -> None:
        notification = await self._get_notification(data)
        settings = await self._get_user_settings(notification.user_id)
        if not settings.receive_telegram_notifications:
            raise UserNotReachable
        await self._end_read_transaction()
        try:
            await self.tg_notifier.send_notification(notification)
        except UserRevokedChannel:
            await self._switch_off(notification.user_id, SocialProvider.TELEGRAM)
            raise

    async def send_notification_to_push(self, data: SendNotificationInput) -> None:
        notification = await self._get_notification(data)
        await self._end_read_transaction()
        await self.push_notifier.send_notification(
            notification, device_id=data.device_id
        )

    async def send_notification_to_vk(self, data: SendNotificationInput) -> None:
        notification = await self._get_notification(data)
        settings = await self._get_user_settings(notification.user_id)
        if not settings.receive_vk_notifications:
            raise UserNotReachable
        await self._end_read_transaction()
        try:
            await self.vk_notifier.send_notification(notification)
        except UserRevokedChannel:
            await self._switch_off(notification.user_id, SocialProvider.VK)
            raise

    async def _switch_off(self, user_id: UserId, channel: SocialProvider) -> None:
        """Stop sending until the user turns the channel back on, which re-checks it."""
        user = await self.user_gateway.get_by_id(user_id, lock=True)
        if user is None:
            return
        if channel is SocialProvider.TELEGRAM:
            user.update_settings(receive_telegram_notifications=False)
        else:
            user.update_settings(receive_vk_notifications=False)
        await self.user_gateway.save(user)
        await self.uow.commit()
        logger.info(
            "Messenger notifications switched off",
            extra={"user_id": str(user_id), "provider": channel.value},
        )


@dataclass(slots=True, frozen=True)
class SendPersonalNotificationInput:
    user_id: UserId
    message_text: str


class SendPersonalNotification:
    def __init__(
        self,
        user_gateway: UserGateway,
        mailing_gateway: MailingGateway,
        current_user_provider: CurrentUserProvider,
        perm_service: PermissionService,
        uow: UnitOfWork,
    ) -> None:
        self.user_gateway = user_gateway
        self.mailing_gateway = mailing_gateway
        self.current_user_provider = current_user_provider
        self.perm_service = perm_service
        self.uow = uow

    async def __call__(self, data: SendPersonalNotificationInput) -> None:
        current_user = await self.current_user_provider.require_user()
        await self.perm_service.ensure(
            user=current_user, permission=Permission.NOTIFICATIONS_SEND
        )

        user = await self.user_gateway.get_by_id(data.user_id)
        if user is None:
            raise UserNotFound

        self.uow.enqueue(
            CreateNotificationCommand(
                notification=NewNotification(
                    id=generate_notification_id(),
                    user_id=user.id,
                    title="Личное сообщение",
                    body=data.message_text,
                    type=NotificationType.MESSAGE,
                    path="/notifications",
                    mailing_id=None,
                ),
            )
        )

        await self.uow.commit()
        logger.info(
            "Personal notification queued",
            extra={
                "actor_id": str(current_user.id),
                "target_user_id": str(user.id),
            },
        )


TEST_NOTIFICATION_COOLDOWN_SECONDS = 60


class SendTestNotification:
    def __init__(
        self,
        current_user_provider: CurrentUserProvider,
        uow: UnitOfWork,
        cooldown: Cooldown,
    ) -> None:
        self.current_user_provider = current_user_provider
        self.uow = uow
        self.cooldown = cooldown

    async def __call__(self) -> None:
        current_user_id = await self.current_user_provider.require_user_id()

        claim = self.cooldown.claim(
            f"test_notification:{current_user_id}", TEST_NOTIFICATION_COOLDOWN_SECONDS
        )
        try:
            async with claim:
                self.uow.enqueue(
                    CreateNotificationCommand(
                        notification=NewNotification(
                            id=generate_notification_id(),
                            user_id=current_user_id,
                            title="Тестовое уведомление",
                            body=(
                                "Проверка каналов уведомлений.\n"
                                "Если канал подключён, ты получишь это сообщение."
                            ),
                            path="/",
                            type=NotificationType.TEST,
                            mailing_id=None,
                        )
                    )
                )
                await self.uow.commit()
        except CooldownActive as e:
            raise TestNotificationTooFast(retry_after=e.details["retry_after"]) from e
