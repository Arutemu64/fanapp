from dataclasses import dataclass

from fanfan.core.vo.ids import PushSubscriptionId
from fanfan.core.vo.user import UserId


@dataclass(frozen=True, slots=True, kw_only=True)
class PushSubscriptionDTO:
    id: PushSubscriptionId
    user_id: UserId
    endpoint: str
    p256dh: str
    auth: str
