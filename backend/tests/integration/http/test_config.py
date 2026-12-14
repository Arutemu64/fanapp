from http import HTTPStatus

from httpx2 import AsyncClient


async def test_public_config_before_login(client: AsyncClient) -> None:
    response = await client.get("/config")

    assert response.status_code == HTTPStatus.OK
    data = response.json()
    assert set(data) == {
        "festival_starts_at",
        "festival_ends_at",
        "quest_enabled",
        "quest_max_award",
        "schedule_changeover_seconds",
        "deployment",
    }
    assert data["deployment"] == {
        "timezone": "Europe/Moscow",
        "notifications": {
            "vapid_public_key": None,
            "telegram_enabled": False,
            "telegram_bot_username": None,
            "vk_enabled": False,
            "vk_group_id": None,
        },
    }
