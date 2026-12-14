import os
from typing import cast

import pytest
from authlib.integrations.starlette_client import OAuth

from fanfan.adapters.config.parsers import get_config
from fanfan.adapters.vk.messages_permission import VkApiMessagesPermission
from fanfan.application.ports.notifier import TelegramNotifierPort, VkNotifierPort
from fanfan.application.ports.vk_messages import VkMessagesPermission
from fanfan.common.paths import REPO_ROOT
from fanfan.core.exceptions.notifications import NotificationChannelUnavailable
from fanfan.core.models.notification import Notification
from fanfan.main.di import create_system_container


async def test_email_only_container(monkeypatch: pytest.MonkeyPatch) -> None:
    monkeypatch.setattr(os, "environ", {"ENV_FILE": str(REPO_ROOT / ".env.example")})
    container = create_system_container(get_config())
    try:
        assert (await container.get(OAuth)).create_client("vk") is None
        permission = await container.get(VkMessagesPermission)
        assert not await permission.is_allowed(1)
        for port in (TelegramNotifierPort, VkNotifierPort):
            notifier = await container.get(port)
            with pytest.raises(NotificationChannelUnavailable):
                await notifier.send_notification(cast("Notification", object()))
    finally:
        await container.close()


async def test_login_and_delivery_are_independent(
    monkeypatch: pytest.MonkeyPatch,
) -> None:
    monkeypatch.setattr(
        os,
        "environ",
        {
            "ENV_FILE": str(REPO_ROOT / ".env.example"),
            "WEB__ENABLED_OAUTH_PROVIDERS": '["telegram"]',
            "BOT__CLIENT_ID": "test",
            "BOT__CLIENT_SECRET": "test-secret",
            "VK__GROUP_TOKEN": "test-token",
            "VK__GROUP_ID": "42",
        },
    )
    container = create_system_container(get_config())
    try:
        oauth = await container.get(OAuth)
        assert oauth.create_client("telegram") is not None
        assert oauth.create_client("vk") is None
        assert isinstance(
            await container.get(VkMessagesPermission), VkApiMessagesPermission
        )
        notifier = await container.get(TelegramNotifierPort)
        with pytest.raises(NotificationChannelUnavailable):
            await notifier.send_notification(cast("Notification", object()))
    finally:
        await container.close()
