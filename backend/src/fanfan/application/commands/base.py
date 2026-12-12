from fanfan.core.events.base import Message


class Command(Message):
    """An instruction enqueued by the unit of work for one handler."""
