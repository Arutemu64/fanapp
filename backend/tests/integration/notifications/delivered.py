from dishka import AsyncContainer
from sqlalchemy import select

from fanfan.adapters.db.gateways.notifications import NotificationGateway
from fanfan.adapters.db.models.delivery import DeliveryORM
from fanfan.core.models.notification import Notification
from fanfan.core.vo.notification import NotificationId


async def delivered_notifications(dishka_request: AsyncContainer) -> list[Notification]:
    """The stored notifications a fan-out handed to the channels, in order."""
    gateway = await dishka_request.get(NotificationGateway)
    notifications: list[Notification] = []
    ids = await gateway.session.scalars(
        select(DeliveryORM.notification_id)
        .where(DeliveryORM.channel == "telegram")
        .order_by(DeliveryORM.id)
    )
    for id_ in ids:
        notification = await gateway.get(NotificationId(id_), lock=False)
        assert notification is not None, "handed over but never stored"
        notifications.append(notification)
    return notifications
