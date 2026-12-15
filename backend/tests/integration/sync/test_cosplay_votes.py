from collections.abc import Callable

import pytest
from dishka import AsyncContainer

from fanfan.adapters.db.gateways.participants import ParticipantGateway
from fanfan.adapters.db.gateways.sync_runs import SyncRunGateway
from fanfan.adapters.db.gateways.votes import VoteGateway
from fanfan.adapters.db.uow import UnitOfWork
from fanfan.application.interactors.sync import ExecuteCosplaySync
from fanfan.application.ports.sources.cosplay import (
    ExternalNomination,
    ExternalParticipant,
)
from fanfan.core.models.user import User
from fanfan.core.vo.sync import SyncRunStatus, SyncSource
from tests.fakes.cosplay_source import FakeCosplaySource

pytestmark = [pytest.mark.asyncio, pytest.mark.integration]


@pytest.mark.parametrize("conflict", [False, True])
async def test_move_out_of_removed_nomination_preserves_votes(
    dishka_request: AsyncContainer,
    sync_operator: User,
    login: Callable[[User], None],
    uow: UnitOfWork,
    *,
    conflict: bool,
) -> None:
    login(sync_operator)
    source = await dishka_request.get(FakeCosplaySource)
    sync = await dishka_request.get(ExecuteCosplaySync)
    participants = await dishka_request.get(ParticipantGateway)
    votes = await dishka_request.get(VoteGateway)
    runs = await dishka_request.get(SyncRunGateway)
    source.nominations = [
        ExternalNomination(1, "a", "А"),
        ExternalNomination(2, "b", "Б"),
    ]
    source.participants = [
        ExternalParticipant(1, 1, 1, "А"),
        ExternalParticipant(2, 2, 2, "Б"),
    ]
    await sync()
    original = await participants.get_by_cosplay2_id(1)
    other = await participants.get_by_cosplay2_id(2)
    assert original
    assert other
    vote_id = await votes.add(user_id=sync_operator.id, participant_id=original.id)
    if conflict:
        await votes.add(user_id=sync_operator.id, participant_id=other.id)
    await uow.commit()

    source.nominations.pop(0)
    source.nominations.append(ExternalNomination(3, "a", "А"))
    source.participants[0] = ExternalParticipant(1, 2, 1, "А")
    await sync()

    run = (await runs.read_latest_by_source())[SyncSource.COSPLAY2]
    assert run.status == (SyncRunStatus.FAILED if conflict else SyncRunStatus.FINISHED)
    if conflict:
        assert run.error
        assert "Cosplay2" in run.error
    assert await votes.count_user_votes(sync_operator.id) == (2 if conflict else 1)
    vote = await votes.get_user_vote_by_nomination(
        original.nomination_id if conflict else other.nomination_id, sync_operator.id
    )
    assert vote
    assert vote.id == vote_id
    assert vote.participant_id == original.id


@pytest.mark.parametrize("empty", [False, True])
async def test_incomplete_snapshot_preserves_participant(
    dishka_request: AsyncContainer,
    sync_operator: User,
    login: Callable[[User], None],
    *,
    empty: bool,
) -> None:
    login(sync_operator)
    source = await dishka_request.get(FakeCosplaySource)
    sync = await dishka_request.get(ExecuteCosplaySync)
    gateway = await dishka_request.get(ParticipantGateway)
    source.nominations = [ExternalNomination(1, "a", "А")]
    source.participants = [ExternalParticipant(1, 1, 1, "А")]
    await sync()
    original = await gateway.get_by_cosplay2_id(1)
    assert original is not None
    source.nominations = [ExternalNomination(2, "b", "Б")]
    if empty:
        source.participants.clear()
    await sync()
    assert await gateway.get_by_cosplay2_id(1) == original
