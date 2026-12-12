from collections.abc import Awaitable, Callable
from datetime import UTC, datetime, timedelta
from unittest.mock import AsyncMock

import pytest
from dishka import AsyncContainer
from sqlalchemy import delete, update
from sqlalchemy.ext.asyncio import AsyncSession

from fanfan.adapters.db.gateways.mailings import MailingGateway
from fanfan.adapters.db.gateways.notifications import NotificationGateway
from fanfan.adapters.db.gateways.users import UserGateway
from fanfan.adapters.db.models import NotificationORM, UserORM
from fanfan.adapters.db.uow import UnitOfWork
from fanfan.application.interactors.notifications.delivery import (
    SendNotification,
    SendNotificationInput,
)
from fanfan.core.exceptions.notifications import (
    NotificationExpired,
    NotificationSuperseded,
    UserNotReachable,
    UserRevokedChannel,
)
from fanfan.core.models.mailing import Mailing
from fanfan.core.models.notification import Notification
from fanfan.core.models.user import User
from fanfan.core.vo.notification import (
    NotificationId,
    NotificationType,
    generate_notification_id,
)
from tests.fakes.notifier import FakePushNotifier, FakeTelegramNotifier, FakeVkNotifier

pytestmark = [pytest.mark.asyncio, pytest.mark.integration]

type Send = Callable[[SendNotification, SendNotificationInput], Awaitable[None]]
type Notifier = FakeTelegramNotifier | FakePushNotifier | FakeVkNotifier
type Messenger = FakeTelegramNotifier | FakeVkNotifier

CHANNELS = [
    pytest.param(
        SendNotification.send_notification_to_telegram,
        FakeTelegramNotifier,
        id="telegram",
    ),
    pytest.param(
        SendNotification.send_notification_to_push, FakePushNotifier, id="push"
    ),
    pytest.param(SendNotification.send_notification_to_vk, FakeVkNotifier, id="vk"),
]
MESSENGERS = [
    pytest.param(
        SendNotification.send_notification_to_telegram,
        FakeTelegramNotifier,
        "receive_telegram_notifications",
        id="telegram",
    ),
    pytest.param(
        SendNotification.send_notification_to_vk,
        FakeVkNotifier,
        "receive_vk_notifications",
        id="vk",
    ),
]


async def _store(
    dishka_request: AsyncContainer,
    visitor: User,
    *,
    notification_type: NotificationType = NotificationType.DEFAULT,
    age: timedelta = timedelta(),
    newer: bool = False,
) -> SendNotificationInput:
    notifications = await dishka_request.get(NotificationGateway)
    session = await dishka_request.get(AsyncSession)
    notification = Notification(
        id=generate_notification_id(),
        user_id=visitor.id,
        title="Внимание",
        body="Тело",
        type=notification_type,
        path=None,
        mailing_id=None,
        seen_at=None,
    )
    await notifications.add_many([notification])
    await session.execute(
        update(NotificationORM)
        .where(NotificationORM.id == notification.id)
        .values(created_at=datetime.now(UTC) - age)
    )
    if newer:
        mailing = Mailing.create(by_user_id=visitor.id)
        mailings = await dishka_request.get(MailingGateway)
        await mailings.add(mailing)
        await notifications.add_many(
            [
                Notification(
                    id=generate_notification_id(),
                    user_id=visitor.id,
                    title=notification.title,
                    body=notification.body,
                    type=notification_type,
                    path=None,
                    mailing_id=mailing.id,
                    seen_at=None,
                )
            ]
        )
    await (await dishka_request.get(UnitOfWork)).commit()
    return SendNotificationInput(notification_id=notification.id)


async def _set_channels(
    dishka_request: AsyncContainer, visitor: User, *, enabled: bool
) -> None:
    users = await dishka_request.get(UserGateway)
    visitor.update_settings(
        receive_telegram_notifications=enabled, receive_vk_notifications=enabled
    )
    await users.save(visitor)
    await (await dishka_request.get(UnitOfWork)).commit()


@pytest.mark.parametrize(("send", "notifier_type"), CHANNELS)
async def test_read_transaction_ends_before_the_external_send(
    dishka_request: AsyncContainer,
    visitor: User,
    monkeypatch: pytest.MonkeyPatch,
    send: Send,
    notifier_type: type[Notifier],
) -> None:
    await _set_channels(dishka_request, visitor, enabled=True)
    data = await _store(dishka_request, visitor)
    session = await dishka_request.get(AsyncSession)
    notifier = await dishka_request.get(notifier_type)
    interactor = await dishka_request.get(SendNotification)

    async def record_send(notification: Notification, **_kwargs: object) -> None:
        assert not session.in_transaction()
        notifier.sent_notifications.append(notification)

    monkeypatch.setattr(notifier, "send_notification", record_send)
    await send(interactor, data)

    assert [n.id for n in notifier.sent_notifications] == [data.notification_id]


@pytest.mark.parametrize(
    "kind", [NotificationType.SCHEDULE_CHANGE, NotificationType.SCHEDULE_SUBSCRIPTION]
)
async def test_stale_schedule_notification_is_expired(
    dishka_request: AsyncContainer, visitor: User, kind: NotificationType
) -> None:
    data = await _store(
        dishka_request, visitor, notification_type=kind, age=timedelta(minutes=11)
    )
    interactor = await dishka_request.get(SendNotification)

    with pytest.raises(NotificationExpired):
        await interactor.send_notification_to_push(data)

    assert (await dishka_request.get(FakePushNotifier)).sent_notifications == []


@pytest.mark.parametrize(
    ("kind", "minutes", "newer"),
    [
        (NotificationType.SCHEDULE_CHANGE, 9, False),
        (NotificationType.SCHEDULE_SUBSCRIPTION, 2, True),
        (NotificationType.BROADCAST, 2, True),
        (NotificationType.BROADCAST, 60, False),
    ],
)
async def test_delivers_a_current_schedule_notice_or_broadcast(
    dishka_request: AsyncContainer,
    visitor: User,
    kind: NotificationType,
    minutes: int,
    *,
    newer: bool,
) -> None:
    data = await _store(
        dishka_request,
        visitor,
        notification_type=kind,
        age=timedelta(minutes=minutes),
        newer=newer,
    )
    interactor = await dishka_request.get(SendNotification)

    await interactor.send_notification_to_push(data)

    notifier = await dishka_request.get(FakePushNotifier)
    assert [n.id for n in notifier.sent_notifications] == [data.notification_id]


@pytest.mark.parametrize(("send", "notifier_type"), CHANNELS)
async def test_superseded_schedule_notification_is_never_sent(
    dishka_request: AsyncContainer,
    visitor: User,
    send: Send,
    notifier_type: type[Notifier],
) -> None:
    data = await _store(
        dishka_request,
        visitor,
        notification_type=NotificationType.SCHEDULE_CHANGE,
        age=timedelta(minutes=2),
        newer=True,
    )
    interactor = await dishka_request.get(SendNotification)

    with pytest.raises(NotificationSuperseded):
        await send(interactor, data)

    assert (await dishka_request.get(notifier_type)).sent_notifications == []


@pytest.mark.parametrize(("send", "notifier_type", "setting"), MESSENGERS)
async def test_messenger_opt_out_is_unreachable(
    dishka_request: AsyncContainer,
    visitor: User,
    send: Send,
    notifier_type: type[Messenger],
    *,
    setting: str,
) -> None:
    await _set_channels(dishka_request, visitor, enabled=False)
    data = await _store(dishka_request, visitor)
    interactor = await dishka_request.get(SendNotification)

    with pytest.raises(UserNotReachable):
        await send(interactor, data)

    assert (await dishka_request.get(notifier_type)).sent_notifications == []


async def test_push_ignores_messenger_opt_outs(
    dishka_request: AsyncContainer, visitor: User
) -> None:
    await _set_channels(dishka_request, visitor, enabled=False)
    data = await _store(dishka_request, visitor)
    interactor = await dishka_request.get(SendNotification)

    await interactor.send_notification_to_push(data)

    notifier = await dishka_request.get(FakePushNotifier)
    assert [n.id for n in notifier.sent_notifications] == [data.notification_id]


async def test_user_deleted_after_notification_read_is_unreachable(
    dishka_request: AsyncContainer, visitor: User, monkeypatch: pytest.MonkeyPatch
) -> None:
    data = await _store(dishka_request, visitor)
    gateway = await dishka_request.get(NotificationGateway)
    session = await dishka_request.get(AsyncSession)
    interactor = await dishka_request.get(SendNotification)
    get_notification = gateway.get

    async def read_then_delete(
        notification_id: NotificationId, *, lock: bool = True
    ) -> Notification | None:
        notification = await get_notification(notification_id, lock=lock)
        await session.execute(delete(UserORM).where(UserORM.id == visitor.id))
        return notification

    monkeypatch.setattr(gateway, "get", read_then_delete)

    with pytest.raises(UserNotReachable):
        await interactor.send_notification_to_telegram(data)

    assert (await dishka_request.get(FakeTelegramNotifier)).sent_notifications == []


@pytest.mark.parametrize(("send", "notifier_type", "setting"), MESSENGERS)
async def test_revoked_messenger_is_switched_off(
    dishka_request: AsyncContainer,
    visitor: User,
    monkeypatch: pytest.MonkeyPatch,
    send: Send,
    notifier_type: type[Messenger],
    *,
    setting: str,
) -> None:
    await _set_channels(dishka_request, visitor, enabled=True)
    data = await _store(dishka_request, visitor)
    notifier = await dishka_request.get(notifier_type)
    monkeypatch.setattr(
        notifier, "send_notification", AsyncMock(side_effect=UserRevokedChannel)
    )
    interactor = await dishka_request.get(SendNotification)

    with pytest.raises(UserRevokedChannel):
        await send(interactor, data)

    users = await dishka_request.get(UserGateway)
    stored = await users.get_by_id(visitor.id)
    assert stored is not None
    assert getattr(stored.settings, setting) is False
