from collections.abc import Callable

import pytest
from dishka import AsyncContainer

from fanfan.application.interactors.notifications.delivery import (
    TEST_NOTIFICATION_COOLDOWN_SECONDS,
    SendTestNotification,
)
from fanfan.core.exceptions import notifications as notification_errors
from fanfan.core.models.user import User
from tests.fakes.event_broker import FakeEventBroker

pytestmark = [pytest.mark.asyncio, pytest.mark.integration]


async def test_a_second_test_within_the_cooldown_is_rejected(
    dishka_request: AsyncContainer, visitor: User, login: Callable[[User], None]
) -> None:
    login(visitor)
    broker = await dishka_request.get(FakeEventBroker)
    send = await dishka_request.get(SendTestNotification)

    await send()
    with pytest.raises(notification_errors.TestNotificationTooFast) as error:
        await send()

    assert len(broker.published_events) == 1
    assert 0 < error.value.details["retry_after"] <= TEST_NOTIFICATION_COOLDOWN_SECONDS


async def test_the_cooldown_is_per_user(
    dishka_request: AsyncContainer,
    visitor: User,
    superuser: User,
    login: Callable[[User], None],
) -> None:
    broker = await dishka_request.get(FakeEventBroker)
    send = await dishka_request.get(SendTestNotification)

    login(visitor)
    await send()
    login(superuser)
    await send()

    assert len(broker.published_events) == 2
