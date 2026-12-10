import enum
from typing import NewType

NominationCode = NewType("NominationCode", str)


class VotingStatus(enum.StrEnum):
    OPEN = "open"
    NOT_AUTHENTICATED = "not_authenticated"
    NO_TICKET = "no_ticket"
    DISABLED = "disabled"
