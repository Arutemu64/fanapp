from typing import override

from fanfan.application.ports.notifier import (
    PushNotifierPort,
    TelegramNotifierPort,
    VkNotifierPort,
)
from fanfan.application.ports.vk_messages import VkMessagesPermission
from fanfan.core.models.notification import Notification
from fanfan.core.vo.ids import PushSubscriptionId


class FakeTelegramNotifier(TelegramNotifierPort):
    """Records Telegram notifications instead of calling the Bot API."""

    def __init__(self) -> None:
        self.sent_notifications: list[Notification] = []

    @override
    async def send_notification(self, notification: Notification) -> None:
        self.sent_notifications.append(notification)


class FakePushNotifier(PushNotifierPort):
    """Records push notifications instead of sending real WebPush messages."""

    def __init__(self) -> None:
        self.sent_notifications: list[Notification] = []

    @override
    async def send_notification(
        self, notification: Notification, *, device_id: PushSubscriptionId | None = None
    ) -> None:
        self.sent_notifications.append(notification)


class FakeVkNotifier(VkNotifierPort):
    """Records VK notifications instead of calling the VK community API."""

    def __init__(self) -> None:
        self.sent_notifications: list[Notification] = []

    @override
    async def send_notification(self, notification: Notification) -> None:
        self.sent_notifications.append(notification)


class FakeVkMessagesPermission(VkMessagesPermission):
    def __init__(self) -> None:
        self.allowed = False
        self.asked: list[int] = []

    @override
    async def is_allowed(self, vk_user_id: int) -> bool:
        self.asked.append(vk_user_id)
        return self.allowed
