from collections.abc import Callable
from datetime import UTC, datetime
from uuid import uuid7

import pytest
from dishka import AsyncContainer

from fanfan.adapters.db.gateways.app_settings import AppSettingsGateway
from fanfan.adapters.db.gateways.nominations import NominationGateway
from fanfan.adapters.db.gateways.outbox import OutboxGateway
from fanfan.adapters.db.gateways.participants import ParticipantGateway
from fanfan.adapters.db.gateways.users import UserGateway
from fanfan.adapters.db.gateways.votes import VoteGateway
from fanfan.adapters.db.uow import UnitOfWork
from fanfan.application.dto.participant import ParticipantRecordDTO
from fanfan.application.interactors.voting import (
    CancelVote,
    CancelVoteInput,
)
from fanfan.core.exceptions.votes import VoteNotFound, VotingDisabled
from fanfan.core.models.nomination import Nomination
from fanfan.core.models.user import User
from fanfan.core.vo.ids import VoteId, generate_nomination_id, generate_participant_id
from fanfan.core.vo.user import UserId, Username, UserRole

pytestmark = [
    pytest.mark.asyncio,
    pytest.mark.integration,
]


async def _set_voting_open(dishka_request: AsyncContainer, *, is_open: bool) -> None:
    settings_gateway = await dishka_request.get(AppSettingsGateway)
    settings = await settings_gateway.get_for_update()
    if is_open:
        settings.set_voting_time_range(
            start=datetime(2020, 1, 1, tzinfo=UTC),
            end=datetime(2099, 1, 1, tzinfo=UTC),
        )
    else:
        settings.set_voting_time_range(start=None, end=None)
    await settings_gateway.save(settings)


async def test_cancel_vote_deletes_vote(
    dishka_request: AsyncContainer,
    visitor_with_ticket: User,
    login: Callable[[User], None],
    outbox: OutboxGateway,
    uow: UnitOfWork,
) -> None:
    interactor = await dishka_request.get(CancelVote)
    nomination_gateway = await dishka_request.get(NominationGateway)
    participant_gateway = await dishka_request.get(ParticipantGateway)
    vote_gateway = await dishka_request.get(VoteGateway)
    login(visitor_with_ticket)
    await _set_voting_open(dishka_request, is_open=True)

    nomination = Nomination(
        id=generate_nomination_id(),
        cosplay2_id=1101,
        code="cancel-vote-test",
        title="Тестовая номинация cancel-vote-test",
        is_votable=True,
    )
    participant = ParticipantRecordDTO(
        id=generate_participant_id(),
        cosplay2_id=2101,
        title="Тестовый участник",
        nomination_id=nomination.id,
        voting_number=1,
    )
    await nomination_gateway.add(nomination)
    await participant_gateway.add(participant)
    vote_id = await vote_gateway.add(
        user_id=visitor_with_ticket.id, participant_id=participant.id
    )
    await uow.commit()

    await interactor(CancelVoteInput(vote_id=vote_id))

    assert await vote_gateway.get(vote_id) is None
    assert (
        await vote_gateway.get_user_vote_by_nomination(
            nomination_id=nomination.id, user_id=visitor_with_ticket.id
        )
        is None
    )
    assert [(m.subject, m.payload) for m in await outbox.fetch_unpublished(1000)] == []


async def test_cancel_vote_for_missing_vote_raises_not_found(
    dishka_request: AsyncContainer,
    visitor_with_ticket: User,
    login: Callable[[User], None],
    outbox: OutboxGateway,
    uow: UnitOfWork,
) -> None:
    interactor = await dishka_request.get(CancelVote)
    login(visitor_with_ticket)
    await _set_voting_open(dishka_request, is_open=True)

    with pytest.raises(VoteNotFound):
        await interactor(CancelVoteInput(vote_id=VoteId(uuid7())))

    assert [(m.subject, m.payload) for m in await outbox.fetch_unpublished(1000)] == []


async def test_cancel_vote_owned_by_another_user_raises_not_found(
    dishka_request: AsyncContainer,
    visitor_with_ticket: User,
    login: Callable[[User], None],
    outbox: OutboxGateway,
    uow: UnitOfWork,
) -> None:
    interactor = await dishka_request.get(CancelVote)
    nomination_gateway = await dishka_request.get(NominationGateway)
    participant_gateway = await dishka_request.get(ParticipantGateway)
    user_gateway = await dishka_request.get(UserGateway)
    vote_gateway = await dishka_request.get(VoteGateway)
    login(visitor_with_ticket)
    await _set_voting_open(dishka_request, is_open=True)

    nomination = Nomination(
        id=generate_nomination_id(),
        cosplay2_id=1102,
        code="cancel-vote-other-user-test",
        title="Тестовая номинация cancel-vote-other-user-test",
        is_votable=True,
    )
    participant = ParticipantRecordDTO(
        id=generate_participant_id(),
        cosplay2_id=2102,
        title="Тестовый участник чужого голоса",
        nomination_id=nomination.id,
        voting_number=1,
    )
    other_user = User(
        id=UserId(uuid7()),
        username=Username("other_visitor"),
        hashed_password=None,
        role=UserRole.VISITOR,
    )
    await nomination_gateway.add(nomination)
    await participant_gateway.add(participant)
    await user_gateway.add(other_user)
    other_vote_id = await vote_gateway.add(
        user_id=other_user.id, participant_id=participant.id
    )
    await uow.commit()

    with pytest.raises(VoteNotFound):
        await interactor(CancelVoteInput(vote_id=other_vote_id))

    assert await vote_gateway.get(other_vote_id) is not None
    assert [(m.subject, m.payload) for m in await outbox.fetch_unpublished(1000)] == []


async def test_cancel_vote_when_voting_closed_raises_access_denied(
    dishka_request: AsyncContainer,
    visitor_with_ticket: User,
    login: Callable[[User], None],
    outbox: OutboxGateway,
    uow: UnitOfWork,
) -> None:
    interactor = await dishka_request.get(CancelVote)
    nomination_gateway = await dishka_request.get(NominationGateway)
    participant_gateway = await dishka_request.get(ParticipantGateway)
    vote_gateway = await dishka_request.get(VoteGateway)
    login(visitor_with_ticket)
    await _set_voting_open(dishka_request, is_open=False)

    nomination = Nomination(
        id=generate_nomination_id(),
        cosplay2_id=1103,
        code="cancel-vote-closed-test",
        title="Тестовая номинация cancel-vote-closed-test",
        is_votable=True,
    )
    participant = ParticipantRecordDTO(
        id=generate_participant_id(),
        cosplay2_id=2103,
        title="Тестовый участник после закрытия",
        nomination_id=nomination.id,
        voting_number=1,
    )
    await nomination_gateway.add(nomination)
    await participant_gateway.add(participant)
    vote_id = await vote_gateway.add(
        user_id=visitor_with_ticket.id, participant_id=participant.id
    )
    await uow.commit()

    with pytest.raises(VotingDisabled):
        await interactor(CancelVoteInput(vote_id=vote_id))

    assert await vote_gateway.get(vote_id) is not None
    assert [(m.subject, m.payload) for m in await outbox.fetch_unpublished(1000)] == []
