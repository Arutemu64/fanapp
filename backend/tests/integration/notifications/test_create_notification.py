from collections.abc import Callable

import pytest
from dishka import AsyncContainer

from fanfan.adapters.db.gateways.notifications import NotificationGateway
from fanfan.adapters.db.uow import UnitOfWork
from fanfan.application.interactors.notifications.delivery import (
    CreateNotification,
    CreateNotificationInput,
)
from fanfan.core.models.notification import NewNotification, Notification
from fanfan.core.models.user import User
from fanfan.core.vo.notification import (
    NotificationType,
    generate_notification_id,
)
from fanfan.core.vo.user import UserId
from tests.integration.notifications.delivered import delivered_notifications

pytestmark = [
    pytest.mark.asyncio,
    pytest.mark.integration,
]


async def test_create_notification_redelivery_is_a_single_row(
    dishka_request: AsyncContainer,
    visitor: User,
) -> None:
    """Replaying the job preserves the inbox row and its delivery records."""
    interactor = await dishka_request.get(CreateNotification)
    notification_gateway = await dishka_request.get(NotificationGateway)

    notification = NewNotification(
        id=generate_notification_id(),
        user_id=visitor.id,
        title="Заголовок",
        body="Тело",
        path=None,
        mailing_id=None,
        type=NotificationType.DEFAULT,
    )
    data = CreateNotificationInput(notification=notification)

    await interactor(data)
    await interactor(data)

    stored = await notification_gateway.get(notification.id)
    assert stored is not None
    assert stored.body == notification.body
    assert len(await delivered_notifications(dishka_request)) == 1


async def test_notification_gateway_add_many_counts_only_new_rows(
    dishka_request: AsyncContainer,
    login: Callable[[User], None],
    visitor: User,
    uow: UnitOfWork,
) -> None:
    """The gateway upsert is what makes a rerun fan-out insert nothing twice."""
    notification_gateway = await dishka_request.get(NotificationGateway)
    login(visitor)

    notification = Notification(
        id=generate_notification_id(),
        user_id=UserId(visitor.id),
        title="Заголовок",
        body="Тело",
        type=NotificationType.DEFAULT,
        path=None,
        mailing_id=None,
        seen_at=None,
    )

    inserted_first = await notification_gateway.add_many([notification])
    await uow.commit()
    inserted_second = await notification_gateway.add_many([notification])
    await uow.commit()

    assert inserted_first == {notification.id}
    assert inserted_second == set()
