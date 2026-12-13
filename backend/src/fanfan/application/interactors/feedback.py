import logging
from typing import Annotated

from pydantic import BaseModel, Field
from pydantic.types import UuidVersion

from fanfan.adapters.db.gateways.feedback import FeedbackGateway
from fanfan.adapters.db.uow import UnitOfWork
from fanfan.application.dto.feedback import FeedbackDTO
from fanfan.application.dto.input import InputModel
from fanfan.application.dto.page import CursorPagination, cut_page
from fanfan.application.services.current_user import CurrentUserProvider
from fanfan.application.services.permissions import PermissionService
from fanfan.core.vo.ids import FeedbackId, generate_feedback_id
from fanfan.core.vo.permission import Permission

logger = logging.getLogger(__name__)


class ListFeedbackInput(BaseModel):
    pagination: CursorPagination


class ListFeedbackOutput(BaseModel):
    feedback: list[FeedbackDTO]
    next_cursor: str | None


class ListFeedback:
    def __init__(
        self,
        feedback_gateway: FeedbackGateway,
        current_user_provider: CurrentUserProvider,
        perm_service: PermissionService,
    ) -> None:
        self.feedback_gateway = feedback_gateway
        self.current_user_provider = current_user_provider
        self.perm_service = perm_service

    async def __call__(self, data: ListFeedbackInput) -> ListFeedbackOutput:
        current_user = await self.current_user_provider.require_user()
        await self.perm_service.ensure(
            user=current_user, permission=Permission.FEEDBACK_READ
        )
        rows = await self.feedback_gateway.read_list_feedback(
            pagination=data.pagination
        )
        feedback, next_cursor = cut_page(rows, data.pagination)
        return ListFeedbackOutput(feedback=feedback, next_cursor=next_cursor)


class SubmitFeedbackInput(InputModel):
    feedback_id: Annotated[FeedbackId, UuidVersion(7)] = Field(
        default_factory=generate_feedback_id,
        description="Reuse this UUIDv7 for all attempts to send one message.",
    )
    text: str = Field(min_length=1, max_length=2000)


class SubmitFeedbackOutput(BaseModel):
    feedback_id: FeedbackId


class SubmitFeedback:
    def __init__(
        self,
        feedback_gateway: FeedbackGateway,
        current_user_provider: CurrentUserProvider,
        uow: UnitOfWork,
    ) -> None:
        self.feedback_gateway = feedback_gateway
        self.current_user_provider = current_user_provider
        self.uow = uow

    async def __call__(
        self,
        data: SubmitFeedbackInput,
    ) -> SubmitFeedbackOutput:
        current_user = await self.current_user_provider.require_user()
        feedback_id = data.feedback_id
        await self.feedback_gateway.add(
            feedback_id=feedback_id, user_id=current_user.id, text=data.text
        )
        await self.uow.commit()
        logger.info(
            "Feedback submitted",
            extra={
                "feedback_id": str(feedback_id),
                "actor_id": str(current_user.id),
            },
        )
        return SubmitFeedbackOutput(feedback_id=feedback_id)
