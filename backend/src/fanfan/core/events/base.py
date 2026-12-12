from typing import ClassVar

from pydantic import BaseModel


class Message(BaseModel):
    """A durable job payload: a domain event or a command (ADR-0040)."""

    subject: ClassVar[str]


class DomainEvent(Message):
    """A fact an aggregate records: past tense, any number of subscribers.

    Commands live in ``application/commands/`` — the instruction to do work
    belongs to the use case that asks for it, not to the domain.
    """
