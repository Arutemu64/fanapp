from sqlalchemy import Select, and_, delete, select, update
from sqlalchemy.ext.asyncio import AsyncSession
from sqlalchemy.orm import undefer

from fanfan.adapters.db.constraints import translate_integrity_error
from fanfan.adapters.db.models import (
    NominationORM,
    ParticipantORM,
    VoteORM,
)
from fanfan.application.dto.participant import (
    ParticipantFullDTO,
    ParticipantRecordDTO,
    ParticipantVoteDTO,
)
from fanfan.core.exceptions.votes import VoteAlreadyExists
from fanfan.core.vo.ids import NominationId, ParticipantId, VoteId
from fanfan.core.vo.user import UserId


def _parse_record(orm: ParticipantORM) -> ParticipantRecordDTO:
    return ParticipantRecordDTO(
        id=ParticipantId(orm.id),
        cosplay2_id=orm.cosplay2_id,
        title=orm.title,
        nomination_id=NominationId(orm.nomination_id),
        voting_number=orm.voting_number,
    )


def _parse_full_dto(
    participant_orm: ParticipantORM, vote_orm: VoteORM | None
) -> ParticipantFullDTO:
    return ParticipantFullDTO(
        id=ParticipantId(participant_orm.id),
        title=participant_orm.title,
        voting_number=participant_orm.voting_number,
        votes_count=participant_orm.votes_count,
        user_vote=ParticipantVoteDTO(id=VoteId(vote_orm.id)) if vote_orm else None,
    )


def _select_participant_dto(
    user_id: UserId | None,
) -> Select[ParticipantORM, VoteORM]:
    return (
        select(ParticipantORM, VoteORM)
        .outerjoin(
            VoteORM,
            and_(
                VoteORM.participant_id == ParticipantORM.id,
                VoteORM.user_id == user_id,
            ),
        )
        .options(undefer(ParticipantORM.votes_count))
    )


class ParticipantGateway:
    def __init__(self, session: AsyncSession) -> None:
        self.session = session

    async def add(self, participant: ParticipantRecordDTO) -> None:
        self.session.add(
            ParticipantORM(
                id=participant.id,
                cosplay2_id=participant.cosplay2_id,
                title=participant.title,
                nomination_id=participant.nomination_id,
                voting_number=participant.voting_number,
            )
        )
        await self.session.flush()

    async def get(self, participant_id: ParticipantId) -> ParticipantRecordDTO | None:
        stmt = (
            select(ParticipantORM)
            .where(ParticipantORM.id == participant_id)
            .with_for_update(of=ParticipantORM)
        )
        participant_orm = await self.session.scalar(stmt)
        return _parse_record(participant_orm) if participant_orm else None

    async def get_by_cosplay2_id(self, cosplay2_id: int) -> ParticipantRecordDTO | None:
        stmt = (
            select(ParticipantORM)
            .where(ParticipantORM.cosplay2_id == cosplay2_id)
            .with_for_update(of=ParticipantORM)
        )
        participant_orm = await self.session.scalar(stmt)
        return _parse_record(participant_orm) if participant_orm else None

    async def save(self, participant: ParticipantRecordDTO) -> None:
        stmt = (
            update(ParticipantORM)
            .where(ParticipantORM.id == participant.id)
            .values(
                cosplay2_id=participant.cosplay2_id,
                title=participant.title,
                nomination_id=participant.nomination_id,
                voting_number=participant.voting_number,
            )
        )
        # The composite FK moves votes in this same statement.
        with translate_integrity_error({"uq_votes_user_nomination": VoteAlreadyExists}):
            await self.session.execute(stmt)

    async def list_cosplay2_ids(self) -> list[int]:
        stmt = select(ParticipantORM.cosplay2_id)
        return list((await self.session.scalars(stmt)).all())

    async def delete_by_cosplay2_ids(self, cosplay2_ids: list[int]) -> None:
        if not cosplay2_ids:
            return
        await self.session.execute(
            delete(ParticipantORM).where(ParticipantORM.cosplay2_id.in_(cosplay2_ids))
        )

    async def read_list_participants(
        self,
        user_id: UserId | None = None,
        nomination_id: NominationId | None = None,
    ) -> list[ParticipantFullDTO]:
        stmt = _select_participant_dto(user_id)

        stmt = stmt.where(
            ParticipantORM.nomination.has(NominationORM.id == nomination_id)
        ).order_by(ParticipantORM.voting_number)

        result = (await self.session.execute(stmt)).all()

        return [
            _parse_full_dto(participant_orm=participant_orm, vote_orm=vote_orm)
            for participant_orm, vote_orm in result
        ]
