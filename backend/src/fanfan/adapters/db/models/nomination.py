from typing import override

from sqlalchemy import UniqueConstraint, func, select, text
from sqlalchemy.orm import (
    Mapped,
    MappedSQLExpression,
    column_property,
    declared_attr,
    mapped_column,
)

from fanfan.adapters.db.models.base import BaseORM
from fanfan.adapters.db.models.mixins.pk import UUIDPrimaryKeyMixin
from fanfan.adapters.db.models.mixins.timestamps import UpdatedAtMixin
from fanfan.adapters.db.models.participant import ParticipantORM


class NominationORM(UUIDPrimaryKeyMixin, UpdatedAtMixin, BaseORM):
    __tablename__ = "nominations"
    __table_args__ = (
        UniqueConstraint("code", deferrable=True),
        UniqueConstraint("title", deferrable=True),
    )

    cosplay2_id: Mapped[int] = mapped_column(unique=True, index=True)
    code: Mapped[str]
    title: Mapped[str]
    is_votable: Mapped[bool] = mapped_column(server_default=text("false"))
    works_url: Mapped[str | None] = mapped_column()

    @declared_attr
    @classmethod
    def participants_count(cls) -> MappedSQLExpression[int]:
        return column_property(
            select(func.count(ParticipantORM.id))
            .where(ParticipantORM.nomination_id == cls.id)
            .correlate_except(ParticipantORM)
            .scalar_subquery(),
            deferred=True,
        )

    @override
    def __str__(self) -> str:
        return self.title
