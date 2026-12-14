from typing import override

from dishka import Provider, Scope, provide

from fanfan.application.ports.notifier import TelegramNotifierPort, VkNotifierPort
from fanfan.application.ports.vk_messages import VkMessagesPermission
from fanfan.core.exceptions.notifications import NotificationChannelUnavailable
from fanfan.core.models.notification import Notification


class DisabledNotifier(TelegramNotifierPort, VkNotifierPort):
    @override
    async def send_notification(self, notification: Notification) -> None:
        raise NotificationChannelUnavailable


class DisabledPermission(VkMessagesPermission):
    @override
    async def is_allowed(self, vk_user_id: int) -> bool:
        return False


class DisabledTelegramProvider(Provider):
    scope = Scope.APP
    notifier = provide(DisabledNotifier, provides=TelegramNotifierPort)


class DisabledVkProvider(Provider):
    scope = Scope.APP
    notifier = provide(DisabledNotifier, provides=VkNotifierPort)
    permission = provide(DisabledPermission, provides=VkMessagesPermission)
