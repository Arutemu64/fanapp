import os
from pathlib import Path
from shutil import copyfile

import pytest

from fanfan.adapters.config.models import EnvConfig
from fanfan.common.paths import REPO_ROOT
from fanfan.main.bootstrap import bootstrap
from fanfan.main.ioc.config import ConfigProvider


def test_public_deployment_allowlist(
    tmp_path: Path, monkeypatch: pytest.MonkeyPatch
) -> None:
    monkeypatch.setattr(os, "environ", {})
    copyfile(REPO_ROOT / ".env.example", tmp_path / ".env.example")
    bootstrap(tmp_path)
    os.environ.update(
        TIMEZONE="Asia/Tokyo",
        BOT__TOKEN="secret-bot",
        BOT__USERNAME="festival_bot",
        VK__GROUP_ID="42",
        VK__GROUP_TOKEN="secret-group",
        PUSH__PRIVATE_KEY_PATH=str(tmp_path / "secrets/private_key.pem"),
        PUSH__PUBLIC_KEY_PATH=str(tmp_path / "secrets/public_key.pem"),
    )
    config = EnvConfig(_env_file=tmp_path / ".env")
    deployment = ConfigProvider().get_deployment(config)
    key = deployment.notifications.vapid_public_key
    assert key
    assert len(key) == 87
    assert deployment.model_dump() == {
        "timezone": "Asia/Tokyo",
        "notifications": {
            "vapid_public_key": key,
            "telegram_enabled": True,
            "telegram_bot_username": "festival_bot",
            "vk_enabled": True,
            "vk_group_id": 42,
        },
    }


def test_missing_keys_do_not_break_public_config(
    tmp_path: Path, monkeypatch: pytest.MonkeyPatch
) -> None:
    monkeypatch.setattr(
        os, "environ", {"PUSH__PRIVATE_KEY_PATH": str(tmp_path / "missing")}
    )
    config = EnvConfig(_env_file=REPO_ROOT / ".env.example")
    channels = ConfigProvider().get_deployment(config).notifications
    assert not channels.telegram_enabled
    assert not channels.vk_enabled
    assert channels.vapid_public_key is None
