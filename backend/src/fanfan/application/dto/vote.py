from dataclasses import dataclass

from fanfan.core.vo.ids import ParticipantId, VoteId
from fanfan.core.vo.user import UserId


@dataclass(frozen=True, slots=True, kw_only=True)
class VoteDTO:
    id: VoteId
    user_id: UserId
    participant_id: ParticipantId
