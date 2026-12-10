from pydantic import BaseModel, ConfigDict

from fanfan.core.vo.ids import NominationId, ParticipantId, VoteId
from fanfan.core.vo.voting import NominationCode


class NominationBaseDTO(BaseModel):
    model_config = ConfigDict(from_attributes=True)

    id: NominationId
    code: NominationCode
    title: str
    works_url: str | None


class NominationVoteDTO(BaseModel):
    model_config = ConfigDict(from_attributes=True)

    id: VoteId
    participant_id: ParticipantId


class NominationVotingDTO(NominationBaseDTO):
    model_config = ConfigDict(from_attributes=True)

    participants_count: int

    user_vote: NominationVoteDTO | None
