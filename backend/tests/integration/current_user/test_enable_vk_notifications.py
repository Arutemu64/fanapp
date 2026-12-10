from collections.abc import Callable

import pytest
import pytest_asyncio
from dishka import AsyncContainer

from fanfan.adapters.db.gateways.social_identity import SocialIdentityGateway
from fanfan.adapters.db.gateways.users import UserGateway
from fanfan.adapters.db.uow import UnitOfWork
from fanfan.application.interactors.current_user import (
    EnableVkNotifications,
)
from fanfan.core.exceptions.notifications import (
    NotificationsCheckTooFast,
    VkMessagesNotAllowed,
)
from fanfan.core.exceptions.users import SocialAccountNotLinked
from fanfan.core.models.user import User
from fanfan.core.vo.social_identity import SocialProvider
from tests.fakes.notifier import FakeVkMessagesPermission

pytestmark = [pytest.mark.asyncio, pytest.mark.integration]

VK_USER_ID = 555


@pytest_asyncio.fixture
async def linked_vk(
    dishka_request: AsyncContainer, visitor: User, uow: UnitOfWork
) -> User:
    identities = await dishka_request.get(SocialIdentityGateway)
    await identities.add(
        user_id=visitor.id,
        provider=SocialProvider.VK,
        subject=str(VK_USER_ID),
        provider_user_id=VK_USER_ID,
    )
    await uow.commit()
    return visitor


@pytest.mark.parametrize("allowed", [True, False])
async def test_vk_setting_follows_community_permission(
    dishka_request: AsyncContainer,
    linked_vk: User,
    login: Callable[[User], None],
    *,
    allowed: bool,
) -> None:
    login(linked_vk)
    enable = await dishka_request.get(EnableVkNotifications)
    permission = await dishka_request.get(FakeVkMessagesPermission)
    users = await dishka_request.get(UserGateway)
    permission.allowed = allowed

    if allowed:
        await enable()
    else:
        with pytest.raises(VkMessagesNotAllowed):
            await enable()

    assert permission.asked == [VK_USER_ID]
    stored = await users.get_by_id(linked_vk.id)
    assert stored is not None
    assert stored.settings.receive_vk_notifications is allowed


async def test_without_a_linked_vk_account_raises(
    dishka_request: AsyncContainer, visitor: User, login: Callable[[User], None]
) -> None:
    login(visitor)
    enable = await dishka_request.get(EnableVkNotifications)

    with pytest.raises(SocialAccountNotLinked):
        await enable()


async def test_a_repeated_check_within_the_cooldown_is_refused(
    dishka_request: AsyncContainer, linked_vk: User, login: Callable[[User], None]
) -> None:
    login(linked_vk)
    enable = await dishka_request.get(EnableVkNotifications)
    permission = await dishka_request.get(FakeVkMessagesPermission)
    permission.allowed = True

    await enable()
    with pytest.raises(NotificationsCheckTooFast):
        await enable()

    assert permission.asked == [VK_USER_ID]
