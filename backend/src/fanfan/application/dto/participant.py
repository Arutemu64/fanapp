from dataclasses import dataclass

from pydantic import BaseModel, ConfigDict

from fanfan.core.vo.ids import NominationId, ParticipantId, VoteId


@dataclass(frozen=True, slots=True, kw_only=True)
class ParticipantRecordDTO:
    id: ParticipantId
    cosplay2_id: int
    title: str
    nomination_id: NominationId
    voting_number: int | None


class ParticipantBaseDTO(BaseModel):
    model_config = ConfigDict(from_attributes=True)

    id: ParticipantId
    title: str
    voting_number: int | None


class ParticipantVoteDTO(BaseModel):
    model_config = ConfigDict(from_attributes=True)

    id: VoteId


class ParticipantFullDTO(ParticipantBaseDTO):
    model_config = ConfigDict(from_attributes=True)

    votes_count: int

    user_vote: ParticipantVoteDTO | None
