from collections.abc import Awaitable, Callable
from http import HTTPStatus

from httpx2 import AsyncClient

from fanfan.core.models.user import User
from fanfan.core.vo.user import generate_user_id


async def test_queued_feedback_requires_the_original_session_owner(
    client: AsyncClient, visitor: User, sign_in: Callable[[User], Awaitable[None]]
) -> None:
    await sign_in(visitor)
    body = {"text": "Спасибо"}
    wrong_owner = await client.post(
        "/feedback", json=body, headers={"X-Expected-User-Id": str(generate_user_id())}
    )
    assert wrong_owner.status_code == HTTPStatus.FORBIDDEN
    accepted = await client.post(
        "/feedback", json=body, headers={"X-Expected-User-Id": str(visitor.id)}
    )
    assert accepted.status_code == HTTPStatus.CREATED
