from typing import TYPE_CHECKING
from uuid import UUID

from sqlalchemy import ForeignKey, ForeignKeyConstraint, UniqueConstraint
from sqlalchemy.orm import Mapped, mapped_column, relationship

from fanfan.adapters.db.models.base import BaseORM
from fanfan.adapters.db.models.mixins.pk import UUIDPrimaryKeyMixin

if TYPE_CHECKING:
    from fanfan.adapters.db.models.nomination import NominationORM
    from fanfan.adapters.db.models.participant import ParticipantORM


class VoteORM(UUIDPrimaryKeyMixin, BaseORM):
    __tablename__ = "votes"
    __table_args__ = (
        ForeignKeyConstraint(
            ["participant_id", "nomination_id"],
            ["participants.id", "participants.nomination_id"],
            name="fk_votes_participant_nomination",
            ondelete="CASCADE",
            onupdate="CASCADE",
        ),
        UniqueConstraint("user_id", "participant_id"),
        UniqueConstraint("user_id", "nomination_id", name="uq_votes_user_nomination"),
    )

    user_id: Mapped[UUID] = mapped_column(ForeignKey("users.id", ondelete="CASCADE"))
    participant_id: Mapped[UUID] = mapped_column(index=True)
    nomination_id: Mapped[UUID] = mapped_column(
        ForeignKey("nominations.id", ondelete="CASCADE"), index=True
    )

    participant: Mapped[ParticipantORM] = relationship(lazy="raise")
    nomination: Mapped[NominationORM] = relationship(lazy="raise", viewonly=True)
