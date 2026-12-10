from typing import NewType
from uuid import UUID, uuid7

FeedbackId = NewType("FeedbackId", UUID)
MailingId = NewType("MailingId", UUID)
NominationId = NewType("NominationId", UUID)
ParticipantId = NewType("ParticipantId", UUID)
PushSubscriptionId = NewType("PushSubscriptionId", UUID)
QuestAwardId = NewType("QuestAwardId", UUID)
SubscriptionId = NewType("SubscriptionId", UUID)
VoteId = NewType("VoteId", UUID)
UserFlagId = NewType("UserFlagId", UUID)


def generate_feedback_id() -> FeedbackId:
    return FeedbackId(uuid7())


def generate_mailing_id() -> MailingId:
    return MailingId(uuid7())


def generate_nomination_id() -> NominationId:
    return NominationId(uuid7())


def generate_participant_id() -> ParticipantId:
    return ParticipantId(uuid7())


def generate_push_subscription_id() -> PushSubscriptionId:
    return PushSubscriptionId(uuid7())


def generate_subscription_id() -> SubscriptionId:
    return SubscriptionId(uuid7())


def generate_vote_id() -> VoteId:
    return VoteId(uuid7())


def generate_user_flag_id() -> UserFlagId:
    return UserFlagId(uuid7())
