from collections.abc import Callable

import pytest
from dishka import AsyncContainer

from fanfan.application.dto.page import CursorPagination
from fanfan.application.interactors.feedback import (
    ListFeedback,
    ListFeedbackInput,
    SubmitFeedback,
    SubmitFeedbackInput,
)
from fanfan.core.exceptions.feedback import FeedbackAlreadyExists
from fanfan.core.models.user import User
from fanfan.core.vo.ids import generate_feedback_id

pytestmark = [pytest.mark.asyncio, pytest.mark.integration]


async def test_feedback_replay_requires_same_author_and_text(
    dishka_request: AsyncContainer,
    feedback_reader: User,
    visitor: User,
    login: Callable[[User], None],
) -> None:
    submit = await dishka_request.get(SubmitFeedback)
    login(visitor)
    data = SubmitFeedbackInput(feedback_id=generate_feedback_id(), text="Спасибо")
    original = await submit(data)
    assert original.feedback_id == data.feedback_id
    assert await submit(data) == original
    with pytest.raises(FeedbackAlreadyExists):
        await submit(data.model_copy(update={"text": "Другой текст"}))

    login(feedback_reader)
    with pytest.raises(FeedbackAlreadyExists):
        await submit(data)
    read = await dishka_request.get(ListFeedback)
    result = await read(ListFeedbackInput(pagination=CursorPagination(limit=10)))
    assert [item.id for item in result.feedback] == [original.feedback_id]
