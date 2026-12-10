from collections.abc import Callable
from unittest.mock import AsyncMock

import pytest
import pytest_asyncio
from dishka import AsyncContainer

from fanfan.adapters.db.gateways.social_identity import SocialIdentityGateway
from fanfan.adapters.db.gateways.users import UserGateway
from fanfan.adapters.db.uow import UnitOfWork
from fanfan.application.interactors.current_user import (
    EnableTelegramNotifications,
)
from fanfan.core.exceptions.notifications import (
    NotificationsCheckTooFast,
    TelegramBotBlocked,
    UserRevokedChannel,
)
from fanfan.core.exceptions.users import SocialAccountNotLinked
from fanfan.core.models.user import User
from fanfan.core.vo.social_identity import SocialProvider
from tests.fakes.notifier import FakeTelegramNotifier

pytestmark = [pytest.mark.asyncio, pytest.mark.integration]


@pytest_asyncio.fixture
async def linked_telegram(
    dishka_request: AsyncContainer, visitor: User, uow: UnitOfWork
) -> User:
    users = await dishka_request.get(UserGateway)
    visitor.update_settings(receive_telegram_notifications=False)
    await users.save(visitor)
    identities = await dishka_request.get(SocialIdentityGateway)
    await identities.add(
        user_id=visitor.id,
        provider=SocialProvider.TELEGRAM,
        subject="telegram-subject",
        provider_user_id=42,
    )
    await uow.commit()
    return visitor


async def test_a_delivered_confirmation_turns_telegram_on(
    dishka_request: AsyncContainer, linked_telegram: User, login: Callable[[User], None]
) -> None:
    login(linked_telegram)
    enable = await dishka_request.get(EnableTelegramNotifications)
    notifier = await dishka_request.get(FakeTelegramNotifier)
    users = await dishka_request.get(UserGateway)

    await enable()

    assert [n.user_id for n in notifier.sent_notifications] == [linked_telegram.id]
    stored = await users.get_by_id(linked_telegram.id)
    assert stored is not None
    assert stored.settings.receive_telegram_notifications is True


async def test_a_blocked_bot_keeps_telegram_off_and_keeps_its_cooldown(
    dishka_request: AsyncContainer,
    linked_telegram: User,
    login: Callable[[User], None],
    monkeypatch: pytest.MonkeyPatch,
) -> None:
    login(linked_telegram)
    enable = await dishka_request.get(EnableTelegramNotifications)
    notifier = await dishka_request.get(FakeTelegramNotifier)
    users = await dishka_request.get(UserGateway)
    send = AsyncMock(side_effect=UserRevokedChannel)
    monkeypatch.setattr(notifier, "send_notification", send)

    with pytest.raises(TelegramBotBlocked):
        await enable()
    with pytest.raises(NotificationsCheckTooFast):
        await enable()

    send.assert_awaited_once()
    stored = await users.get_by_id(linked_telegram.id)
    assert stored is not None
    assert stored.settings.receive_telegram_notifications is False


async def test_without_a_linked_telegram_account_raises(
    dishka_request: AsyncContainer, visitor: User, login: Callable[[User], None]
) -> None:
    login(visitor)
    enable = await dishka_request.get(EnableTelegramNotifications)

    with pytest.raises(SocialAccountNotLinked):
        await enable()


async def test_a_repeated_check_within_the_cooldown_is_refused(
    dishka_request: AsyncContainer, linked_telegram: User, login: Callable[[User], None]
) -> None:
    login(linked_telegram)
    enable = await dishka_request.get(EnableTelegramNotifications)
    notifier = await dishka_request.get(FakeTelegramNotifier)

    await enable()
    with pytest.raises(NotificationsCheckTooFast):
        await enable()

    assert len(notifier.sent_notifications) == 1
