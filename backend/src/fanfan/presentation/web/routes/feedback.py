from typing import Annotated

from dishka import FromDishka
from dishka.integrations.fastapi import inject
from fastapi import APIRouter, Query

from fanfan.application.dto.page import CursorPagination
from fanfan.application.interactors.feedback import (
    ListFeedback,
    ListFeedbackInput,
    ListFeedbackOutput,
    SubmitFeedback,
    SubmitFeedbackInput,
    SubmitFeedbackOutput,
)
from fanfan.presentation.web.responses import AUTH_RESPONSES
from fanfan.presentation.web.schemas.error import ProblemDetails
from fanfan.presentation.web.schemas.page import PageCursorQuery
from fanfan.presentation.web.security import session_security

feedback_router = APIRouter(
    tags=["Feedback"],
    prefix="/feedback",
    dependencies=[session_security],
    responses=AUTH_RESPONSES,
)


@feedback_router.post(
    "",
    status_code=201,
    summary="Submit app feedback",
    description="Submits free-text feedback about the app from the current user.",
    responses={
        409: {
            "model": ProblemDetails,
            "description": "The feedback ID belongs to another submission.",
        },
        201: {"description": "Feedback submitted successfully."},
    },
)
@inject
async def submit_feedback(
    data: SubmitFeedbackInput,
    interactor: FromDishka[SubmitFeedback],
) -> SubmitFeedbackOutput:
    return await interactor(data)


@feedback_router.get(
    "",
    summary="List app feedback",
    description="Returns a paginated list of feedback submitted by users, newest "
    "first. Requires the feedback:read permission.",
    responses={
        200: {"description": "Feedback retrieved successfully."},
    },
)
@inject
async def list_feedback(
    interactor: FromDishka[ListFeedback],
    limit: Annotated[int, Query(ge=1, le=100)] = 20,
    cursor: PageCursorQuery = None,
) -> ListFeedbackOutput:
    data = ListFeedbackInput(
        pagination=CursorPagination.from_token(limit=limit, cursor=cursor)
    )
    return await interactor(data)
