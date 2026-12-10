import pytest
from dishka import AsyncContainer

from fanfan.adapters.auth.password_hasher import PasswordHasher
from fanfan.adapters.db.gateways.users import UserGateway
from fanfan.application.interactors.users import (
    CreateUser,
    CreateUserInput,
)
from fanfan.application.services.user import UserService
from fanfan.core.exceptions.users import UserAlreadyExists, UsernameProfanity
from fanfan.core.models.user import User
from fanfan.core.vo.user import Username, UserRole

pytestmark = [
    pytest.mark.asyncio,
    pytest.mark.integration,
]

_PASSWORD = "supersecret123"


async def test_creates_a_user_with_a_hashed_password(
    dishka_request: AsyncContainer,
) -> None:
    create_user = await dishka_request.get(CreateUser)
    user_gateway = await dishka_request.get(UserGateway)
    password_hasher = await dishka_request.get(PasswordHasher)

    created = await create_user(
        CreateUserInput(username="tester", password=_PASSWORD, role=UserRole.ORGANIZER)
    )

    stored = await user_gateway.get_by_username("tester")
    assert stored is not None
    assert stored.id == created.id
    assert stored.role is UserRole.ORGANIZER
    assert stored.hashed_password is not None
    assert stored.hashed_password != _PASSWORD
    assert await password_hasher.verify(_PASSWORD, stored.hashed_password)


async def test_duplicate_username_is_rejected(
    dishka_request: AsyncContainer,
) -> None:
    create_user = await dishka_request.get(CreateUser)

    await create_user(
        CreateUserInput(username="tester", password=_PASSWORD, role=UserRole.ORGANIZER)
    )
    with pytest.raises(UserAlreadyExists):
        await create_user(
            CreateUserInput(
                username="tester", password=_PASSWORD, role=UserRole.ORGANIZER
            )
        )


async def test_profane_username_is_rejected(
    dishka_request: AsyncContainer,
) -> None:
    create_user = await dishka_request.get(CreateUser)

    with pytest.raises(UsernameProfanity):
        await create_user(
            CreateUserInput(
                username="fuck", password=_PASSWORD, role=UserRole.ORGANIZER
            )
        )


async def test_generate_username_retries_taken_names(
    dishka_request: AsyncContainer, visitor: User, monkeypatch: pytest.MonkeyPatch
) -> None:
    service = await dishka_request.get(UserService)
    available = Username("ТихийГорностай42")
    candidates = iter((visitor.username, visitor.username, available))
    monkeypatch.setattr(
        "fanfan.application.services.user.generate_username_candidate",
        candidates.__next__,
    )

    assert await service.generate_username() == available
