import logging
from datetime import datetime

from pydantic import AwareDatetime, BaseModel, ConfigDict

from fanfan.adapters.db.gateways.app_settings import AppSettingsGateway
from fanfan.adapters.db.gateways.nominations import NominationGateway
from fanfan.adapters.db.gateways.participants import ParticipantGateway
from fanfan.adapters.db.gateways.tickets import TicketGateway
from fanfan.adapters.db.gateways.users import UserGateway
from fanfan.adapters.db.gateways.votes import VoteGateway
from fanfan.adapters.db.uow import UnitOfWork
from fanfan.application.dto.input import InputModel
from fanfan.application.dto.nomination import NominationVotingDTO
from fanfan.application.dto.participant import ParticipantFullDTO
from fanfan.application.dto.realtime import SSEEventName, SSEMessage
from fanfan.application.dto.user import UserBaseDTO
from fanfan.application.dto.voting import VotingDashboardNominationDTO
from fanfan.application.ports.realtime_gateway import RealtimeGateway
from fanfan.application.services.current_user import CurrentUserProvider
from fanfan.application.services.permissions import PermissionService
from fanfan.application.services.voting import VotingService
from fanfan.core.exceptions.nominations import NominationNotFound
from fanfan.core.exceptions.participants import ParticipantNotFound
from fanfan.core.exceptions.settings import AppSettingsNotFound
from fanfan.core.exceptions.votes import VoteAlreadyExists, VoteNotFound
from fanfan.core.vo.ids import NominationId, ParticipantId, VoteId
from fanfan.core.vo.permission import Permission
from fanfan.core.vo.voting import NominationCode, VotingStatus

logger = logging.getLogger(__name__)


class AddVoteInput(InputModel):
    participant_id: ParticipantId


class AddVoteOutput(BaseModel):
    vote_id: VoteId


class AddVote:
    def __init__(
        self,
        participant_gateway: ParticipantGateway,
        nomination_gateway: NominationGateway,
        vote_gateway: VoteGateway,
        uow: UnitOfWork,
        vote_service: VotingService,
        current_user_provider: CurrentUserProvider,
        ticket_gateway: TicketGateway,
    ) -> None:
        self.participant_gateway = participant_gateway
        self.nomination_gateway = nomination_gateway
        self.vote_gateway = vote_gateway
        self.uow = uow
        self.vote_service = vote_service
        self.current_user_provider = current_user_provider
        self.ticket_gateway = ticket_gateway

    async def __call__(
        self,
        data: AddVoteInput,
    ) -> AddVoteOutput:
        current_user = await self.current_user_provider.require_user()
        ticket = await self.ticket_gateway.get_by_user_id(current_user.id)
        await self.vote_service.ensure_user_can_vote(user=current_user, ticket=ticket)

        participant = await self.participant_gateway.get(data.participant_id)
        if participant is None:
            raise ParticipantNotFound

        nomination = await self.nomination_gateway.get(participant.nomination_id)
        if nomination is None:
            raise NominationNotFound
        nomination.ensure_votable()

        if await self.vote_gateway.get_user_vote_by_nomination(
            nomination_id=participant.nomination_id, user_id=current_user.id
        ):
            raise VoteAlreadyExists

        vote_id = await self.vote_gateway.add(
            user_id=current_user.id, participant_id=data.participant_id
        )
        await self.uow.commit()

        logger.info(
            "Vote added",
            extra={
                "vote_id": str(vote_id),
                "actor_id": str(current_user.id),
                "participant_id": str(data.participant_id),
            },
        )
        return AddVoteOutput(vote_id=vote_id)


class CancelVoteInput(BaseModel):
    vote_id: VoteId


class CancelVote:
    def __init__(
        self,
        vote_gateway: VoteGateway,
        uow: UnitOfWork,
        vote_service: VotingService,
        current_user_provider: CurrentUserProvider,
        ticket_gateway: TicketGateway,
    ) -> None:
        self.vote_gateway = vote_gateway
        self.uow = uow
        self.vote_service = vote_service
        self.current_user_provider = current_user_provider
        self.ticket_gateway = ticket_gateway

    async def __call__(self, data: CancelVoteInput) -> None:
        current_user = await self.current_user_provider.require_user()
        ticket = await self.ticket_gateway.get_by_user_id(current_user.id)
        await self.vote_service.ensure_user_can_vote(user=current_user, ticket=ticket)

        vote = await self.vote_gateway.get(data.vote_id)
        if vote is None or vote.user_id != current_user.id:
            raise VoteNotFound
        await self.vote_gateway.delete(vote.id)
        await self.uow.commit()
        logger.info(
            "Vote cancelled",
            extra={
                "vote_id": str(vote.id),
                "actor_id": str(current_user.id),
                "participant_id": str(vote.participant_id),
            },
        )


class DrawVotingContestWinnerOutput(BaseModel):
    winner: UserBaseDTO | None
    pool_size: int


class DrawVotingContestWinner:
    """Pick one random user from the voting-contest pool (everyone who voted in
    every votable nomination). Stateless: each call draws afresh and may repeat a
    previous winner, matching a live on-stage draw."""

    def __init__(
        self,
        user_gateway: UserGateway,
        current_user_provider: CurrentUserProvider,
        perm_service: PermissionService,
    ) -> None:
        self.user_gateway = user_gateway
        self.current_user_provider = current_user_provider
        self.perm_service = perm_service

    async def __call__(self) -> DrawVotingContestWinnerOutput:
        current_user = await self.current_user_provider.require_user()
        await self.perm_service.ensure(
            user=current_user, permission=Permission.VOTING_MANAGE
        )

        winner, pool_size = await self.user_gateway.draw_voting_contest_winner()

        return DrawVotingContestWinnerOutput(winner=winner, pool_size=pool_size)


class GetVotingDashboardOutput(BaseModel):
    voting_starts_at: datetime | None
    voting_ends_at: datetime | None
    contest_pool_size: int
    nominations: list[VotingDashboardNominationDTO]


class GetVotingDashboard:
    """Organizer view of the running vote: the voting time range, every
    nomination with whether it is in voting and its leader, and the size of the
    prize-draw pool."""

    def __init__(
        self,
        app_settings_gateway: AppSettingsGateway,
        nomination_gateway: NominationGateway,
        user_gateway: UserGateway,
        current_user_provider: CurrentUserProvider,
        perm_service: PermissionService,
    ) -> None:
        self.app_settings_gateway = app_settings_gateway
        self.nomination_gateway = nomination_gateway
        self.user_gateway = user_gateway
        self.current_user_provider = current_user_provider
        self.perm_service = perm_service

    async def __call__(self) -> GetVotingDashboardOutput:
        current_user = await self.current_user_provider.require_user()
        await self.perm_service.ensure(
            user=current_user, permission=Permission.VOTING_MANAGE
        )

        settings = await self.app_settings_gateway.get()
        nominations = await self.nomination_gateway.read_dashboard_nominations()
        contest_pool_size = await self.user_gateway.count_voting_contest_pool()

        return GetVotingDashboardOutput(
            voting_starts_at=settings.voting_starts_at,
            voting_ends_at=settings.voting_ends_at,
            contest_pool_size=contest_pool_size,
            nominations=nominations,
        )


class GetVotingNominationInput(BaseModel):
    nomination_code: NominationCode


class GetVotingNominationOutput(NominationVotingDTO):
    model_config = ConfigDict(from_attributes=True)

    participants: list[ParticipantFullDTO]


class GetVotingNomination:
    def __init__(
        self,
        participant_gateway: ParticipantGateway,
        nomination_gateway: NominationGateway,
        current_user_provider: CurrentUserProvider,
    ) -> None:
        self.participant_gateway = participant_gateway
        self.nomination_gateway = nomination_gateway
        self.current_user_provider = current_user_provider

    async def __call__(
        self,
        data: GetVotingNominationInput,
    ) -> GetVotingNominationOutput:
        current_user_id = await self.current_user_provider.get_user_id()
        nomination = await self.nomination_gateway.read_voting_dto(
            nomination_code=data.nomination_code,
            user_id=current_user_id,
        )
        if nomination is None:
            raise NominationNotFound

        participants = await self.participant_gateway.read_list_participants(
            user_id=current_user_id,
            nomination_id=nomination.id,
        )

        return GetVotingNominationOutput(
            id=nomination.id,
            code=nomination.code,
            title=nomination.title,
            works_url=nomination.works_url,
            user_vote=nomination.user_vote,
            participants_count=nomination.participants_count,
            participants=participants,
        )


class GetVotingStatusOutput(BaseModel):
    can_vote: bool
    status: VotingStatus
    voting_starts_at: datetime | None
    voting_ends_at: datetime | None


class GetVotingStatus:
    def __init__(
        self,
        voting_service: VotingService,
        current_user_provider: CurrentUserProvider,
        ticket_gateway: TicketGateway,
    ) -> None:
        self.voting_service = voting_service
        self.current_user_provider = current_user_provider
        self.ticket_gateway = ticket_gateway

    async def __call__(self) -> GetVotingStatusOutput:
        current_user = await self.current_user_provider.get_user()
        if current_user is None:
            start, end = await self.voting_service.get_voting_window()
            return GetVotingStatusOutput(
                can_vote=False,
                status=VotingStatus.NOT_AUTHENTICATED,
                voting_starts_at=start,
                voting_ends_at=end,
            )
        ticket = await self.ticket_gateway.get_by_user_id(current_user.id)
        state = await self.voting_service.get_voting_state(current_user, ticket)
        return GetVotingStatusOutput(
            can_vote=state.status == VotingStatus.OPEN,
            status=state.status,
            voting_starts_at=state.voting_starts_at,
            voting_ends_at=state.voting_ends_at,
        )


class ListVotingNominationsOutput(BaseModel):
    nominations: list[NominationVotingDTO]


class ListVotingNominations:
    def __init__(
        self,
        nomination_gateway: NominationGateway,
        current_user_provider: CurrentUserProvider,
    ) -> None:
        self.nomination_gateway = nomination_gateway
        self.current_user_provider = current_user_provider

    async def __call__(self) -> ListVotingNominationsOutput:
        current_user_id = await self.current_user_provider.get_user_id()
        nominations = await self.nomination_gateway.read_list_votable_nominations(
            user_id=current_user_id
        )
        return ListVotingNominationsOutput(nominations=nominations)


class SetNominationVotableInput(BaseModel):
    nomination_id: NominationId
    is_votable: bool


class SetNominationVotable:
    """Include a nomination in the vote or take it out (voting:manage).

    Votes already cast stay; a nomination taken out only stops taking new ones.
    """

    def __init__(
        self,
        nomination_gateway: NominationGateway,
        current_user_provider: CurrentUserProvider,
        perm_service: PermissionService,
        uow: UnitOfWork,
    ) -> None:
        self.nomination_gateway = nomination_gateway
        self.current_user_provider = current_user_provider
        self.perm_service = perm_service
        self.uow = uow

    async def __call__(self, data: SetNominationVotableInput) -> None:
        current_user = await self.current_user_provider.require_user()
        await self.perm_service.ensure(
            user=current_user, permission=Permission.VOTING_MANAGE
        )

        # Locked: the save writes every column, so it must not race a sync.
        nomination = await self.nomination_gateway.get_for_update(data.nomination_id)
        if nomination is None:
            raise NominationNotFound
        if nomination.is_votable == data.is_votable:
            return

        nomination.is_votable = data.is_votable
        await self.nomination_gateway.save(nomination)
        await self.uow.commit()
        logger.info(
            "Nomination votable set to %s",
            data.is_votable,
            extra={
                "nomination_id": str(nomination.id),
                "actor_id": str(current_user.id),
            },
        )


class SetVotingTimeRangeInput(InputModel):
    voting_starts_at: AwareDatetime | None
    voting_ends_at: AwareDatetime | None


class SetVotingTimeRange:
    """Set the time range during which visitors can vote. Split out from
    festival settings so running the vote is gated by voting:manage, not
    settings:manage."""

    def __init__(
        self,
        settings_gateway: AppSettingsGateway,
        current_user_provider: CurrentUserProvider,
        perm_service: PermissionService,
        uow: UnitOfWork,
        realtime: RealtimeGateway,
    ) -> None:
        self.settings_gateway = settings_gateway
        self.current_user_provider = current_user_provider
        self.perm_service = perm_service
        self.uow = uow
        self.realtime = realtime

    async def __call__(self, data: SetVotingTimeRangeInput) -> None:
        current_user = await self.current_user_provider.require_user()
        await self.perm_service.ensure(
            user=current_user, permission=Permission.VOTING_MANAGE
        )

        settings = await self.settings_gateway.get_for_update()
        if settings is None:
            raise AppSettingsNotFound

        if (
            settings.voting_starts_at == data.voting_starts_at
            and settings.voting_ends_at == data.voting_ends_at
        ):
            return

        settings.set_voting_time_range(
            start=data.voting_starts_at, end=data.voting_ends_at
        )
        await self.settings_gateway.save(settings)
        await self.uow.commit()
        logger.info(
            "Voting time range updated: %s – %s",
            data.voting_starts_at,
            data.voting_ends_at,
            extra={"actor_id": str(current_user.id)},
        )

        await self.realtime.publish(SSEMessage(SSEEventName.CONFIG_UPDATED))
