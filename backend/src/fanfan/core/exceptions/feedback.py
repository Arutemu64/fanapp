from fanfan.core.exceptions.base import Conflict


class FeedbackAlreadyExists(Conflict):
    code = "FEEDBACK_ALREADY_EXISTS"
