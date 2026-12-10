from collections.abc import Callable

import pytest
from dishka import AsyncContainer
from sqlalchemy import event
from sqlalchemy.ext.asyncio import AsyncSession

from fanfan.application.interactors.settings import GetSettings
from fanfan.application.interactors.voting import GetVotingStatus
from fanfan.core.models.user import User

pytestmark = [pytest.mark.asyncio, pytest.mark.integration]


@pytest.mark.parametrize("interactor_type", [GetSettings, GetVotingStatus])
async def test_read_interactors_do_not_lock_the_current_user(
    dishka_request: AsyncContainer,
    settings_editor: User,
    login: Callable[[User], None],
    interactor_type: type[GetSettings | GetVotingStatus],
) -> None:
    login(settings_editor)
    read = await dishka_request.get(interactor_type)
    session = await dishka_request.get(AsyncSession)

    statements: list[str] = []

    def record_statement(
        _connection: object, _cursor: object, statement: str, *_: object
    ) -> None:
        statements.append(" ".join(statement.upper().split()))

    connection = (await session.connection()).sync_connection
    event.listen(connection, "before_cursor_execute", record_statement)
    try:
        await read()
    finally:
        event.remove(connection, "before_cursor_execute", record_statement)

    user_selects = [stmt for stmt in statements if " FROM USERS " in stmt]
    assert user_selects
    assert all(" FOR " not in stmt for stmt in user_selects)
