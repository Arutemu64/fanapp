from uuid import uuid7

import pytest
from dishka import AsyncContainer
from sqlalchemy import func, select, text, update

from fanfan.adapters.db.gateways.deliveries import DeliveryGateway
from fanfan.adapters.db.gateways.push_subscriptions import PushSubscriptionGateway
from fanfan.adapters.db.models.delivery import DeliveryORM
from fanfan.adapters.db.uow import UnitOfWork
from fanfan.application.commands.notifications import DeliverBatchCommand
from fanfan.application.interactors.notifications.delivery import (
    CreateNotification,
    CreateNotificationInput,
)
from fanfan.core.models.notification import NewNotification
from fanfan.core.models.user import User
from fanfan.core.vo.notification import (
    DeliveryChannel,
    DeliveryStatus,
    NotificationType,
    generate_notification_id,
)

pytestmark = [pytest.mark.asyncio, pytest.mark.integration]


async def test_replay_preserves_one_delivery_per_destination(
    dishka_request: AsyncContainer, visitor: User, uow: UnitOfWork
) -> None:
    subscriptions = await dishka_request.get(PushSubscriptionGateway)
    for _ in range(2):
        await subscriptions.add(
            user_id=visitor.id,
            endpoint=f"https://example.org/{uuid7()}",
            p256dh="key",
            auth="token",
        )
    create = await dishka_request.get(CreateNotification)
    item = NewNotification(
        id=generate_notification_id(),
        user_id=visitor.id,
        title="Title",
        body="body",
        type=NotificationType.MESSAGE,
        path=None,
        mailing_id=None,
    )
    await create(CreateNotificationInput(notification=item))
    await create(CreateNotificationInput(notification=item))
    rows = await uow.session.scalars(
        text(
            "SELECT channel FROM notification_deliveries "
            "WHERE notification_id=:id ORDER BY channel"
        ),
        {"id": item.id},
    )
    assert rows.all() == [
        DeliveryChannel.PUSH,
        DeliveryChannel.PUSH,
        DeliveryChannel.TELEGRAM,
        DeliveryChannel.VK,
    ]
    assert (
        await uow.session.scalar(
            text(
                "SELECT count(*) FROM jobstore.procrastinate_jobs "
                "WHERE task_name='cmd.notifications.deliver'"
            )
        )
        == 3
    )


async def test_expired_lease_is_reclaimed_and_late_result_ignored(
    dishka_request: AsyncContainer,
    visitor: User,
    uow: UnitOfWork,
) -> None:
    create = await dishka_request.get(CreateNotification)
    item = NewNotification(
        id=generate_notification_id(),
        user_id=visitor.id,
        title="Title",
        body="body",
        type=NotificationType.MESSAGE,
        path=None,
        mailing_id=None,
    )
    await create(CreateNotificationInput(notification=item))
    gateway = await dishka_request.get(DeliveryGateway)
    batch_id = await uow.session.scalar(select(DeliveryORM.batch_id).limit(1))
    assert batch_id is not None
    command = DeliverBatchCommand(batch_id=batch_id, channel=DeliveryChannel.TELEGRAM)
    (first,) = await gateway.claim(command, limit=1)
    await uow.commit()
    assert await gateway.claim(command, limit=1) == []
    await uow.session.execute(
        update(DeliveryORM).where(DeliveryORM.id == first.id).values(due_at=func.now())
    )
    (second,) = await gateway.claim(command, limit=1)
    await uow.commit()
    await gateway.settle(second, DeliveryStatus.ACCEPTED)
    await gateway.settle(first, DeliveryStatus.RETRY, retry_in=1)
    await uow.commit()
    assert await gateway.claim(command, limit=1) == []
    assert (
        await uow.session.scalar(
            select(DeliveryORM.status).where(DeliveryORM.id == first.id)
        )
        == DeliveryStatus.ACCEPTED
    )
