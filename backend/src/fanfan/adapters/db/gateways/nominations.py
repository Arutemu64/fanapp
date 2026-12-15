from collections.abc import AsyncGenerator
from contextlib import asynccontextmanager

from sqlalchemy import Select, and_, delete, func, select, text
from sqlalchemy.ext.asyncio import AsyncSession
from sqlalchemy.orm import undefer

from fanfan.adapters.db.models import NominationORM, ParticipantORM, VoteORM
from fanfan.application.dto.nomination import NominationVoteDTO, NominationVotingDTO
from fanfan.application.dto.voting import ContenderDTO, VotingDashboardNominationDTO
from fanfan.core.models.nomination import Nomination
from fanfan.core.vo.ids import NominationId, ParticipantId, VoteId
from fanfan.core.vo.user import UserId
from fanfan.core.vo.voting import NominationCode


def _from_model(model: Nomination) -> NominationORM:
    return NominationORM(
        id=model.id,
        cosplay2_id=model.cosplay2_id,
        code=model.code,
        title=model.title,
        is_votable=model.is_votable,
        works_url=model.works_url,
    )


def _to_model(orm: NominationORM) -> Nomination:
    return Nomination(
        id=NominationId(orm.id),
        cosplay2_id=orm.cosplay2_id,
        code=orm.code,
        title=orm.title,
        is_votable=orm.is_votable,
        works_url=orm.works_url,
    )


def _parse_voting_dto(
    nomination_orm: NominationORM, vote_orm: VoteORM | None
) -> NominationVotingDTO:
    return NominationVotingDTO(
        id=NominationId(nomination_orm.id),
        code=NominationCode(nomination_orm.code),
        title=nomination_orm.title,
        works_url=nomination_orm.works_url,
        participants_count=nomination_orm.participants_count,
        user_vote=NominationVoteDTO(
            id=VoteId(vote_orm.id),
            participant_id=ParticipantId(vote_orm.participant_id),
        )
        if vote_orm
        else None,
    )


def _select_nomination_voting_dto(
    user_id: UserId | None,
) -> Select[NominationORM, VoteORM]:
    return (
        select(NominationORM, VoteORM)
        .outerjoin(
            VoteORM,
            and_(
                VoteORM.user_id == user_id,
                VoteORM.participant.has(
                    ParticipantORM.nomination_id == NominationORM.id
                ),
            ),
        )
        .options(undefer(NominationORM.participants_count))
    )


class NominationGateway:
    def __init__(self, session: AsyncSession) -> None:
        self.session = session

    async def add(self, nomination: Nomination) -> None:
        nomination_orm = _from_model(nomination)
        self.session.add(nomination_orm)
        await self.session.flush()

    async def get(self, nomination_id: NominationId) -> Nomination | None:
        nomination_orm = await self.session.get(NominationORM, nomination_id)
        return _to_model(nomination_orm) if nomination_orm else None

    async def get_for_update(self, nomination_id: NominationId) -> Nomination | None:
        stmt = (
            select(NominationORM)
            .where(NominationORM.id == nomination_id)
            .with_for_update()
        )
        nomination_orm = await self.session.scalar(stmt)
        return _to_model(nomination_orm) if nomination_orm else None

    async def get_by_cosplay2_id(self, cosplay2_id: int) -> Nomination | None:
        stmt = (
            select(NominationORM)
            .where(NominationORM.cosplay2_id == cosplay2_id)
            .with_for_update()
        )
        nomination_orm = await self.session.scalar(stmt)
        return _to_model(nomination_orm) if nomination_orm else None

    async def count_votable(self) -> int:
        stmt = select(func.count(NominationORM.id)).where(
            NominationORM.is_votable.is_(True)
        )
        return await self.session.scalar(stmt) or 0

    async def read_dashboard_nominations(self) -> list[VotingDashboardNominationDTO]:
        votes_count = func.count(VoteORM.id)
        ranked = (
            select(
                ParticipantORM.id.label("participant_id"),
                ParticipantORM.title.label("participant_title"),
                ParticipantORM.nomination_id.label("nomination_id"),
                votes_count.label("votes_count"),
                func.row_number()
                .over(
                    partition_by=ParticipantORM.nomination_id,
                    order_by=(votes_count.desc(), ParticipantORM.voting_number.asc()),
                )
                .label("rank"),
            )
            .outerjoin(VoteORM, VoteORM.participant_id == ParticipantORM.id)
            .group_by(ParticipantORM.id)
            .subquery()
        )

        total_votes = (
            select(func.count(VoteORM.id))
            .join(ParticipantORM, VoteORM.participant_id == ParticipantORM.id)
            .where(ParticipantORM.nomination_id == NominationORM.id)
            .correlate(NominationORM)
            .scalar_subquery()
        )

        stmt = (
            select(
                NominationORM.id,
                NominationORM.code,
                NominationORM.title,
                NominationORM.is_votable,
                total_votes.label("total_votes"),
                ranked.c.participant_id,
                ranked.c.participant_title,
                ranked.c.votes_count,
            )
            .outerjoin(
                ranked,
                and_(
                    ranked.c.nomination_id == NominationORM.id,
                    ranked.c.rank == 1,
                ),
            )
            .order_by(NominationORM.title)
        )

        rows = (await self.session.execute(stmt)).all()

        nominations: list[VotingDashboardNominationDTO] = []
        for row in rows:
            if row.participant_id is not None and row.votes_count > 0:
                leader = ContenderDTO(
                    participant_id=ParticipantId(row.participant_id),
                    title=row.participant_title,
                    votes_count=row.votes_count,
                )
            else:
                leader = None
            nominations.append(
                VotingDashboardNominationDTO(
                    id=NominationId(row.id),
                    code=NominationCode(row.code),
                    title=row.title,
                    is_votable=row.is_votable,
                    total_votes=row.total_votes,
                    leader=leader,
                )
            )
        return nominations

    async def save(self, nomination: Nomination) -> None:
        await self.session.merge(_from_model(nomination))
        await self.session.flush()

    @asynccontextmanager
    async def defer_import_uniqueness(self) -> AsyncGenerator[None]:
        # A replacement may reuse a retired code, title or voting number.
        # Check the final snapshot before commit, including inside a savepoint.
        constraints = (
            "SET CONSTRAINTS uq_nominations_code, uq_nominations_title, "
            "uq_participants_nomination_id "
        )
        await self.session.execute(text(constraints + "DEFERRED"))
        yield
        await self.session.execute(text(constraints + "IMMEDIATE"))

    async def delete_retired_empty(self, active_ids: set[int]) -> None:
        if active_ids:
            await self.session.execute(
                delete(NominationORM).where(
                    NominationORM.cosplay2_id.not_in(active_ids),
                    ~select(ParticipantORM.id)
                    .where(ParticipantORM.nomination_id == NominationORM.id)
                    .exists(),
                )
            )

    async def read_voting_dto(
        self, nomination_code: NominationCode, user_id: UserId | None = None
    ) -> NominationVotingDTO | None:
        stmt = _select_nomination_voting_dto(user_id).where(
            NominationORM.code == nomination_code,
            NominationORM.is_votable.is_(True),
        )

        result = (await self.session.execute(stmt)).first()

        if result:
            nomination_orm, vote_orm = result
            return _parse_voting_dto(nomination_orm=nomination_orm, vote_orm=vote_orm)
        return None

    async def read_list_votable_nominations(
        self, user_id: UserId | None = None
    ) -> list[NominationVotingDTO]:
        stmt = _select_nomination_voting_dto(user_id).where(
            NominationORM.is_votable.is_(True)
        )

        results = (await self.session.execute(stmt)).all()

        return [
            _parse_voting_dto(nomination_orm=nomination_orm, vote_orm=vote_orm)
            for nomination_orm, vote_orm in results
        ]
