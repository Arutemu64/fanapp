import json
from dataclasses import dataclass
from datetime import timedelta
from uuid import UUID, uuid7

from sqlalchemy import func, insert, select, text, update
from sqlalchemy.ext.asyncio import AsyncSession

from fanfan.adapters.db.models.delivery import DeliveryORM
from fanfan.adapters.db.models.push_subscription import PushSubscriptionORM
from fanfan.application.commands.notifications import DeliverBatchCommand
from fanfan.core.vo.notification import DeliveryChannel, DeliveryStatus, NotificationId
from fanfan.core.vo.user import UserId

MAX_ATTEMPTS = 5
DELIVERY_LEASE = timedelta(minutes=2)


@dataclass(frozen=True, slots=True)
class Claim:
    id: UUID
    notification_id: NotificationId
    destination_id: UUID
    lease: UUID
    attempts: int


class DeliveryGateway:
    def __init__(self, session: AsyncSession) -> None:
        self.session = session

    async def stage(
        self, batch_id: UUID, recipients: dict[NotificationId, UserId]
    ) -> list[DeliveryChannel]:
        users = set(recipients.values())
        devices = await self.session.execute(
            select(PushSubscriptionORM.user_id, PushSubscriptionORM.id).where(
                PushSubscriptionORM.user_id.in_(users)
            )
        )
        subscriptions: dict[UUID, list[UUID]] = {}
        for user_id, device_id in devices:
            subscriptions.setdefault(user_id, []).append(device_id)
        channels: list[DeliveryChannel] = [DeliveryChannel.TELEGRAM, DeliveryChannel.VK]
        rows = [
            {
                "batch_id": batch_id,
                "notification_id": notification_id,
                "channel": channel,
                "destination_id": user_id,
            }
            for notification_id, user_id in recipients.items()
            for channel in channels
        ]
        if subscriptions:
            channels.append(DeliveryChannel.PUSH)
            rows.extend(
                {
                    "batch_id": batch_id,
                    "notification_id": notification_id,
                    "channel": DeliveryChannel.PUSH,
                    "destination_id": device,
                }
                for notification_id, user_id in recipients.items()
                for device in subscriptions.get(user_id, [])
            )
        await self.session.execute(insert(DeliveryORM), rows)
        await self.session.execute(
            select(
                func.pg_notify("fanfan_live", json.dumps({"batch_id": str(batch_id)}))
            )
        )
        return channels

    async def claim(self, command: DeliverBatchCommand, limit: int) -> list[Claim]:
        stmt = (
            select(DeliveryORM)
            .where(
                DeliveryORM.batch_id == command.batch_id,
                DeliveryORM.channel == command.channel,
                DeliveryORM.due_at <= func.now(),
            )
            .order_by(DeliveryORM.due_at, DeliveryORM.id)
            .limit(limit)
            .with_for_update(skip_locked=True)
        )
        claims = []
        for row in await self.session.scalars(stmt):
            if row.attempts >= MAX_ATTEMPTS:
                # The worker died during the last permitted send.
                row.status = DeliveryStatus.AMBIGUOUS
                row.due_at = None
                row.lease = None
                row.last_error = "LeaseExpired"
                continue
            row.attempts += 1
            row.status = DeliveryStatus.SENDING
            lease = uuid7()
            row.lease = lease
            row.due_at = func.now() + DELIVERY_LEASE
            claims.append(
                Claim(
                    row.id,
                    NotificationId(row.notification_id),
                    row.destination_id,
                    lease,
                    row.attempts,
                )
            )
        return claims

    async def settle(
        self,
        claim: Claim,
        status: DeliveryStatus,
        *,
        error: str | None = None,
        retry_in: int | None = None,
    ) -> None:
        # A late response cannot overwrite a replacement worker's decision.
        stmt = (
            update(DeliveryORM)
            .where(DeliveryORM.id == claim.id, DeliveryORM.lease == claim.lease)
            .values(
                status=status,
                lease=None,
                last_error=error,
                due_at=func.now() + timedelta(seconds=retry_in)
                if retry_in is not None
                else None,
            )
        )
        await self.session.execute(stmt)

    async def due_batches(self) -> list[DeliverBatchCommand]:
        # Ignore batches that already have a queued or running job, including
        # pending rows behind a large broadcast. Matches enqueue_job's lock.
        rows = await self.session.execute(
            text("""
            SELECT batch_id,channel FROM (
                SELECT batch_id,channel,min(due_at) AS oldest
                FROM notification_deliveries WHERE due_at <= now()
                GROUP BY batch_id,channel
            ) AS due
            WHERE NOT EXISTS (
                SELECT 1 FROM jobstore.procrastinate_jobs j
                WHERE j.lock = 'deliver:' || batch_id::text || ':' || channel
                AND j.status IN ('todo','doing')
            )
            ORDER BY oldest LIMIT 100
        """)
        )
        return [
            DeliverBatchCommand(batch_id=batch_id, channel=channel)
            for batch_id, channel in rows
        ]
