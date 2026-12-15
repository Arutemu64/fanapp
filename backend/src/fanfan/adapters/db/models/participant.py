from typing import TYPE_CHECKING, override
from uuid import UUID

from sqlalchemy import ForeignKey, UniqueConstraint, func, select
from sqlalchemy.orm import (
    Mapped,
    MappedSQLExpression,
    column_property,
    declared_attr,
    mapped_column,
    relationship,
)

from fanfan.adapters.db.models.base import BaseORM
from fanfan.adapters.db.models.mixins.pk import UUIDPrimaryKeyMixin
from fanfan.adapters.db.models.mixins.timestamps import UpdatedAtMixin
from fanfan.adapters.db.models.vote import VoteORM

if TYPE_CHECKING:
    from fanfan.adapters.db.models.nomination import NominationORM


class ParticipantORM(UUIDPrimaryKeyMixin, UpdatedAtMixin, BaseORM):
    __tablename__ = "participants"
    __table_args__ = (
        UniqueConstraint("nomination_id", "voting_number", deferrable=True),
        UniqueConstraint("id", "nomination_id", name="uq_participants_id_nomination"),
    )

    cosplay2_id: Mapped[int] = mapped_column(unique=True, index=True)
    title: Mapped[str] = mapped_column()
    voting_number: Mapped[int | None] = mapped_column()
    nomination_id: Mapped[UUID] = mapped_column(
        ForeignKey("nominations.id", ondelete="CASCADE"),
    )

    nomination: Mapped[NominationORM] = relationship(lazy="raise")

    @declared_attr
    @classmethod
    def votes_count(cls) -> MappedSQLExpression[int]:
        return column_property(
            select(func.count(VoteORM.id))
            .where(VoteORM.participant_id == cls.id)
            .correlate_except(VoteORM)
            .scalar_subquery(),
            deferred=True,
        )

    @override
    def __str__(self) -> str:
        return self.title
