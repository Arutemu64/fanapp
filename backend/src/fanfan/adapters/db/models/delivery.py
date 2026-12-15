from datetime import datetime
from uuid import UUID

from sqlalchemy import (
    CheckConstraint,
    DateTime,
    ForeignKey,
    Index,
    Text,
    UniqueConstraint,
    func,
)
from sqlalchemy.orm import Mapped, mapped_column

from fanfan.adapters.db.models.base import BaseORM, str_enum_column
from fanfan.adapters.db.models.mixins.pk import UUIDPrimaryKeyMixin
from fanfan.adapters.db.models.mixins.timestamps import UpdatedAtMixin
from fanfan.core.vo.notification import DeliveryChannel, DeliveryStatus


class DeliveryORM(UUIDPrimaryKeyMixin, UpdatedAtMixin, BaseORM):
    __tablename__ = "notification_deliveries"
    __table_args__ = (
        UniqueConstraint(
            "notification_id",
            "channel",
            "destination_id",
            name="uq_delivery_destination",
        ),
        CheckConstraint("attempts >= 0", name="attempts_nonnegative"),
        CheckConstraint(
            "(status = 'sending') = (lease IS NOT NULL)", name="valid_lease"
        ),
        Index("ix_delivery_batch", "batch_id", "channel", "due_at"),
        Index("ix_delivery_due", "due_at", postgresql_where="due_at IS NOT NULL"),
    )

    notification_id: Mapped[UUID] = mapped_column(
        ForeignKey("notifications.id", ondelete="CASCADE")
    )
    channel: Mapped[DeliveryChannel] = str_enum_column(
        DeliveryChannel, name="delivery_channel", length=None
    )
    destination_id: Mapped[UUID]
    batch_id: Mapped[UUID]
    status: Mapped[DeliveryStatus] = str_enum_column(
        DeliveryStatus,
        name="delivery_status",
        length=None,
        server_default=DeliveryStatus.PENDING.value,
    )
    attempts: Mapped[int] = mapped_column(server_default="0")
    # NULL is terminal. While sending, this is the lease deadline.
    due_at: Mapped[datetime | None] = mapped_column(
        DateTime(timezone=True), server_default=func.now()
    )
    lease: Mapped[UUID | None]
    last_error: Mapped[str | None] = mapped_column(Text())
