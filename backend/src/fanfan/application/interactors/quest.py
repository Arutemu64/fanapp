import logging
from datetime import UTC, datetime, timedelta
from typing import Annotated

from pydantic import BaseModel, Field
from pydantic.types import UuidVersion

from fanfan.adapters.db.gateways.app_settings import AppSettingsGateway
from fanfan.adapters.db.gateways.quest_awards import QuestAwardGateway
from fanfan.adapters.db.gateways.users import UserGateway
from fanfan.adapters.db.uow import UnitOfWork
from fanfan.application.commands.notifications import CreateNotificationCommand
from fanfan.application.dto.input import InputModel
from fanfan.application.dto.page import CursorPagination, cut_page
from fanfan.application.dto.quest import (
    LeaderboardEntryDTO,
    QuestAwardItemDTO,
    QuestHistoryItemDTO,
    QuestPlayerDTO,
)
from fanfan.application.services.current_user import CurrentUserProvider
from fanfan.application.services.permissions import PermissionService
from fanfan.core.exceptions.quest import QuestAwardAlreadyExists, QuestAwardNotFound
from fanfan.core.exceptions.users import UserNotFound
from fanfan.core.models.quest_award import QuestAward, cancel_refusal
from fanfan.core.vo.ids import QuestAwardId
from fanfan.core.vo.permission import Permission
from fanfan.core.vo.user import USER_NUMBER_MAX, USER_NUMBER_MIN, UserNumber

logger = logging.getLogger(__name__)


class AwardQuestPointsInput(InputModel):
    award_id: Annotated[
        QuestAwardId,
        UuidVersion(7),
        Field(description="UUIDv7 the client generates once per award form."),
    ]
    user_number: Annotated[UserNumber, Field(ge=USER_NUMBER_MIN, le=USER_NUMBER_MAX)]
    amount: int = Field(ge=1)
    message: str = Field(min_length=1, max_length=200)


class AwardQuestPointsOutput(BaseModel):
    award_id: QuestAwardId


class AwardQuestPoints:
    def __init__(
        self,
        settings_gateway: AppSettingsGateway,
        quest_award_gateway: QuestAwardGateway,
        user_gateway: UserGateway,
        current_user_provider: CurrentUserProvider,
        perm_service: PermissionService,
        uow: UnitOfWork,
    ) -> None:
        self.settings_gateway = settings_gateway
        self.quest_award_gateway = quest_award_gateway
        self.user_gateway = user_gateway
        self.current_user_provider = current_user_provider
        self.perm_service = perm_service
        self.uow = uow

    async def __call__(self, data: AwardQuestPointsInput) -> AwardQuestPointsOutput:
        current_user = await self.current_user_provider.require_user()
        await self.perm_service.ensure(
            user=current_user, permission=Permission.QUEST_AWARD
        )
        settings = await self.settings_gateway.get()
        settings.ensure_quest_enabled()

        message = data.message.strip()
        player = await self.user_gateway.get_by_number(data.user_number)
        if player is None:
            raise UserNotFound

        existing = await self.quest_award_gateway.get(data.award_id)
        if existing is not None:
            if not existing.is_same_award(
                user_id=player.id,
                amount=data.amount,
                message=message,
                awarded_by=current_user.id,
            ):
                raise QuestAwardAlreadyExists
            logger.info(
                "Quest award replayed",
                extra={
                    "award_id": str(existing.id),
                    "actor_id": str(current_user.id),
                },
            )
            return AwardQuestPointsOutput(award_id=existing.id)

        award = QuestAward.create(
            award_id=data.award_id,
            user_id=player.id,
            amount=data.amount,
            message=message,
            awarded_by=current_user.id,
            max_amount=settings.quest.max_award,
            now=datetime.now(UTC),
        )
        await self.quest_award_gateway.add(award)
        self.uow.enqueue(
            CreateNotificationCommand(notification=award.award_notification())
        )
        await self.uow.commit()

        logger.info(
            "Quest points awarded",
            extra={
                "award_id": str(award.id),
                "actor_id": str(current_user.id),
                "target_user_id": str(player.id),
                "amount": award.amount,
            },
        )
        return AwardQuestPointsOutput(award_id=award.id)


class CancelQuestAward:
    def __init__(
        self,
        settings_gateway: AppSettingsGateway,
        quest_award_gateway: QuestAwardGateway,
        current_user_provider: CurrentUserProvider,
        perm_service: PermissionService,
        uow: UnitOfWork,
    ) -> None:
        self.settings_gateway = settings_gateway
        self.quest_award_gateway = quest_award_gateway
        self.current_user_provider = current_user_provider
        self.perm_service = perm_service
        self.uow = uow

    async def __call__(self, award_id: QuestAwardId) -> None:
        current_user = await self.current_user_provider.require_user()
        can_manage = await self.perm_service.has(current_user, Permission.QUEST_MANAGE)
        if not can_manage:
            await self.perm_service.ensure(
                user=current_user, permission=Permission.QUEST_AWARD
            )
        settings = await self.settings_gateway.get()
        settings.ensure_quest_enabled()

        award = await self.quest_award_gateway.get_for_update(award_id)
        if award is None:
            raise QuestAwardNotFound

        award.cancel(
            by_user_id=current_user.id,
            can_manage=can_manage,
            cancel_window=timedelta(minutes=settings.quest.cancel_window_minutes),
            now=datetime.now(UTC),
        )
        await self.quest_award_gateway.save(award)
        self.uow.enqueue(
            CreateNotificationCommand(notification=award.cancellation_notification())
        )
        await self.uow.commit()

        logger.info(
            "Quest award cancelled",
            extra={"award_id": str(award.id), "actor_id": str(current_user.id)},
        )


_MAX_RESULTS = 10


class FindQuestPlayersInput(BaseModel):
    search: str = Field(min_length=1, max_length=64)


class FindQuestPlayersOutput(BaseModel):
    players: list[QuestPlayerDTO]


class FindQuestPlayers:
    """Volunteers look a player up by number or username when their QR will not scan.

    Gated on quest:award rather than users:read: it reveals only names and
    points, never the email or ticket the user directory shows.
    """

    def __init__(
        self,
        settings_gateway: AppSettingsGateway,
        quest_award_gateway: QuestAwardGateway,
        current_user_provider: CurrentUserProvider,
        perm_service: PermissionService,
    ) -> None:
        self.settings_gateway = settings_gateway
        self.quest_award_gateway = quest_award_gateway
        self.current_user_provider = current_user_provider
        self.perm_service = perm_service

    async def __call__(self, data: FindQuestPlayersInput) -> FindQuestPlayersOutput:
        current_user = await self.current_user_provider.require_user()
        await self.perm_service.ensure(
            user=current_user, permission=Permission.QUEST_AWARD
        )
        settings = await self.settings_gateway.get()
        settings.ensure_quest_enabled()

        players = await self.quest_award_gateway.read_players_by_search(
            data.search, _MAX_RESULTS
        )
        return FindQuestPlayersOutput(players=players)


LEADERBOARD_SIZE = 10


class GetQuestOutput(BaseModel):
    points: int
    rank: int | None
    leaderboard_entries: list[LeaderboardEntryDTO]
    own_entry: LeaderboardEntryDTO | None


class GetQuest:
    def __init__(
        self,
        settings_gateway: AppSettingsGateway,
        quest_award_gateway: QuestAwardGateway,
        current_user_provider: CurrentUserProvider,
    ) -> None:
        self.settings_gateway = settings_gateway
        self.quest_award_gateway = quest_award_gateway
        self.current_user_provider = current_user_provider

    async def __call__(self) -> GetQuestOutput:
        current_user = await self.current_user_provider.require_user()
        settings = await self.settings_gateway.get()
        settings.ensure_quest_enabled()

        leaderboard, own = await self.quest_award_gateway.read_leaderboard(
            limit=LEADERBOARD_SIZE, user_id=current_user.id
        )
        if own is None:
            return GetQuestOutput(
                points=0, rank=None, leaderboard_entries=leaderboard, own_entry=None
            )

        own_entry = None
        if own.rank > LEADERBOARD_SIZE:
            own_entry = own
        return GetQuestOutput(
            points=own.player.points,
            rank=own.rank,
            leaderboard_entries=leaderboard,
            own_entry=own_entry,
        )


class GetQuestPlayer:
    def __init__(
        self,
        settings_gateway: AppSettingsGateway,
        quest_award_gateway: QuestAwardGateway,
        current_user_provider: CurrentUserProvider,
        perm_service: PermissionService,
    ) -> None:
        self.settings_gateway = settings_gateway
        self.quest_award_gateway = quest_award_gateway
        self.current_user_provider = current_user_provider
        self.perm_service = perm_service

    async def __call__(self, number: UserNumber) -> QuestPlayerDTO:
        current_user = await self.current_user_provider.require_user()
        await self.perm_service.ensure(
            user=current_user, permission=Permission.QUEST_AWARD
        )
        settings = await self.settings_gateway.get()
        settings.ensure_quest_enabled()

        player = await self.quest_award_gateway.read_player(number)
        if player is None:
            raise UserNotFound
        return player


class ListQuestAwardsInput(BaseModel):
    pagination: CursorPagination


class ListQuestAwardsOutput(BaseModel):
    awards: list[QuestAwardItemDTO]
    next_cursor: str | None


class ListQuestAwards:
    """The awards a volunteer gave, so they can spot and undo a slip.

    Holders of quest:manage see every volunteer's awards: they settle disputes.
    """

    def __init__(
        self,
        settings_gateway: AppSettingsGateway,
        quest_award_gateway: QuestAwardGateway,
        current_user_provider: CurrentUserProvider,
        perm_service: PermissionService,
    ) -> None:
        self.settings_gateway = settings_gateway
        self.quest_award_gateway = quest_award_gateway
        self.current_user_provider = current_user_provider
        self.perm_service = perm_service

    async def __call__(self, data: ListQuestAwardsInput) -> ListQuestAwardsOutput:
        current_user = await self.current_user_provider.require_user()
        can_manage = await self.perm_service.has(current_user, Permission.QUEST_MANAGE)
        if not can_manage:
            await self.perm_service.ensure(
                user=current_user, permission=Permission.QUEST_AWARD
            )
        settings = await self.settings_gateway.get()
        settings.ensure_quest_enabled()

        awarded_by = None
        if not can_manage:
            awarded_by = current_user.id
        rows = await self.quest_award_gateway.read_awards_page(
            pagination=data.pagination, awarded_by=awarded_by
        )
        page, next_cursor = cut_page(rows, data.pagination)

        cancel_window = timedelta(minutes=settings.quest.cancel_window_minutes)
        now = datetime.now(UTC)
        awards: list[QuestAwardItemDTO] = []
        for award in page:
            awarded_by_id = None
            if award.awarded_by is not None:
                awarded_by_id = award.awarded_by.id
            refusal = cancel_refusal(
                awarded_by=awarded_by_id,
                created_at=award.created_at,
                cancelled_at=award.cancelled_at,
                by_user_id=current_user.id,
                can_manage=can_manage,
                cancel_window=cancel_window,
                now=now,
            )
            awards.append(
                QuestAwardItemDTO(**award.model_dump(), can_cancel=refusal is None)
            )
        return ListQuestAwardsOutput(awards=awards, next_cursor=next_cursor)


class ListQuestHistoryInput(BaseModel):
    pagination: CursorPagination


class ListQuestHistoryOutput(BaseModel):
    awards: list[QuestHistoryItemDTO]
    next_cursor: str | None


class ListQuestHistory:
    """A player's own awards, cancelled ones included, so the balance adds up."""

    def __init__(
        self,
        settings_gateway: AppSettingsGateway,
        quest_award_gateway: QuestAwardGateway,
        current_user_provider: CurrentUserProvider,
    ) -> None:
        self.settings_gateway = settings_gateway
        self.quest_award_gateway = quest_award_gateway
        self.current_user_provider = current_user_provider

    async def __call__(self, data: ListQuestHistoryInput) -> ListQuestHistoryOutput:
        current_user = await self.current_user_provider.require_user()
        settings = await self.settings_gateway.get()
        settings.ensure_quest_enabled()

        rows = await self.quest_award_gateway.read_awards_page(
            pagination=data.pagination, user_id=current_user.id
        )
        page, next_cursor = cut_page(rows, data.pagination)
        awards = [QuestHistoryItemDTO(**award.model_dump()) for award in page]
        return ListQuestHistoryOutput(awards=awards, next_cursor=next_cursor)
