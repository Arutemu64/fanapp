from sqlalchemy import and_, delete, func, select
from sqlalchemy.ext.asyncio import AsyncSession

from fanfan.adapters.db.constraints import translate_integrity_error
from fanfan.adapters.db.models import ParticipantORM, VoteORM
from fanfan.application.dto.vote import VoteDTO
from fanfan.core.exceptions.participants import ParticipantNotFound
from fanfan.core.exceptions.votes import VoteAlreadyExists
from fanfan.core.vo.ids import NominationId, ParticipantId, VoteId, generate_vote_id
from fanfan.core.vo.user import UserId


def _parse_dto(orm: VoteORM) -> VoteDTO:
    return VoteDTO(
        id=VoteId(orm.id),
        user_id=UserId(orm.user_id),
        participant_id=ParticipantId(orm.participant_id),
    )


class VoteGateway:
    def __init__(self, session: AsyncSession) -> None:
        self.session = session

    async def add(self, *, user_id: UserId, participant_id: ParticipantId) -> VoteId:
        vote_id = generate_vote_id()
        nomination_id = await self.session.scalar(
            select(ParticipantORM.nomination_id).where(
                ParticipantORM.id == participant_id
            )
        )
        if nomination_id is None:
            raise ParticipantNotFound
        vote_orm = VoteORM(
            id=vote_id,
            user_id=user_id,
            participant_id=participant_id,
            nomination_id=nomination_id,
        )
        with translate_integrity_error(
            {
                "fk_votes_participant_id_participants": ParticipantNotFound,
                "uq_votes_user_id": VoteAlreadyExists,
                "uq_votes_user_nomination": VoteAlreadyExists,
            }
        ):
            self.session.add(vote_orm)
            await self.session.flush()
        return vote_id

    async def get(self, vote_id: VoteId) -> VoteDTO | None:
        vote_orm = await self.session.scalar(
            select(VoteORM).where(VoteORM.id == vote_id).with_for_update()
        )
        if vote_orm is None:
            return None
        return _parse_dto(vote_orm)

    async def get_user_vote_by_nomination(
        self, nomination_id: NominationId, user_id: UserId
    ) -> VoteDTO | None:
        vote_orm = await self.session.scalar(
            select(VoteORM)
            .where(
                and_(
                    VoteORM.user_id == user_id,
                    VoteORM.nomination_id == nomination_id,
                ),
            )
            .with_for_update()
        )
        if vote_orm is None:
            return None
        return _parse_dto(vote_orm)

    async def count_user_votes(self, user_id: UserId) -> int:
        return (
            await self.session.scalar(
                select(func.count(VoteORM.id)).where(VoteORM.user_id == user_id)
            )
            or 0
        )

    async def delete_all_by_user(self, user_id: UserId) -> None:
        await self.session.execute(delete(VoteORM).where(VoteORM.user_id == user_id))

    async def delete(self, vote_id: VoteId) -> None:
        await self.session.execute(delete(VoteORM).where(VoteORM.id == vote_id))
