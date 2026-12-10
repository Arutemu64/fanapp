import logging
from datetime import timedelta
from uuid import UUID

from pydantic import BaseModel

from fanfan.adapters.db.gateways.outbox import OutboxGateway
from fanfan.adapters.db.uow import UnitOfWork
from fanfan.application.dto.outbox import OutboxMessage
from fanfan.application.ports.events_broker import EventBroker

logger = logging.getLogger(__name__)


class OutboxConfig(BaseModel):
    """Tuning for the outbox relay and retention (application policy).

    Lives in the application layer because the relay/retention interactors
    consume it; main/presentation populate it from env and inject it.
    """

    poll_interval_seconds: float = 10.0
    batch_size: int = 100
    retention_days: int = 7


_RETRY_BASE_DELAY = timedelta(seconds=1)
_RETRY_MAX_DELAY = timedelta(minutes=5)
_RETRY_MAX_EXPONENT = 16
_STUCK_AFTER_ATTEMPTS = 10


def _retry_delay(attempt: int) -> timedelta:
    exponent = min(attempt - 1, _RETRY_MAX_EXPONENT)
    multiplier = 1 << exponent
    return min(_RETRY_BASE_DELAY * multiplier, _RETRY_MAX_DELAY)


class PublishOutboxEvents:
    """Outbox relay: deliver pending domain events to NATS, then mark them sent.

    Invoked per wake (a Postgres NOTIFY on insert, or a backstop poll tick) and
    drains the backlog to empty before returning. At-least-once: a row is only
    marked published after NATS acks it, so a crash mid-batch just redelivers on
    the next wake. Consumers stay idempotent and JetStream dedups on the row id.
    A row whose publish fails is held back with a growing delay rather than
    retried at the head of the queue, so it cannot stall the rows behind it.
    """

    def __init__(
        self,
        outbox_gateway: OutboxGateway,
        events_broker: EventBroker,
        uow: UnitOfWork,
        config: OutboxConfig,
    ) -> None:
        self.outbox_gateway = outbox_gateway
        self.events_broker = events_broker
        self.uow = uow
        self.config = config

    async def __call__(self) -> None:
        while True:
            messages = await self.outbox_gateway.fetch_unpublished(
                self.config.batch_size
            )
            if not messages:
                return
            failed = await self._publish_batch(messages)
            if failed:
                return
            if len(messages) < self.config.batch_size:
                return

    async def _publish_batch(self, messages: list[OutboxMessage]) -> bool:
        """Publish in order until one fails; return whether one failed."""
        published_ids: list[UUID] = []
        failed = False
        try:
            for message in messages:
                try:
                    await self.events_broker.publish_raw(
                        subject=message.subject,
                        payload=message.payload,
                        message_id=str(message.id),
                        occurred_at=message.created_at,
                        trace_headers=message.trace_headers,
                    )
                except Exception as error:  # noqa: BLE001
                    await self._hold_back(message, error)
                    failed = True
                    break
                published_ids.append(message.id)
        finally:
            if published_ids:
                await self.outbox_gateway.mark_published(published_ids)
            if published_ids or failed:
                await self.uow.commit()
            if published_ids:
                logger.info(
                    "Outbox relay published events",
                    extra={
                        "relay_event": "published",
                        "event_count": len(published_ids),
                    },
                )
        return failed

    async def _hold_back(self, message: OutboxMessage, error: Exception) -> None:
        attempt = message.attempts + 1
        retry_in = _retry_delay(attempt)
        await self.outbox_gateway.record_failed_attempt(
            message.id, f"{type(error).__name__}: {error}", retry_in
        )
        extra = {
            "outbox_event_id": str(message.id),
            "subject": message.subject,
            "attempt": attempt,
            "retry_in_seconds": retry_in.total_seconds(),
        }
        if attempt == _STUCK_AFTER_ATTEMPTS:
            logger.error(
                "Outbox event stuck; still retrying",
                exc_info=error,
                extra={**extra, "relay_event": "publish_stuck"},
            )
        else:
            logger.warning(
                "Outbox publish failed; retry scheduled",
                exc_info=error,
                extra={**extra, "relay_event": "publish_failed"},
            )


class PurgeOutboxEvents:
    """Retention job: drop delivered outbox rows older than the configured age."""

    def __init__(
        self,
        outbox_gateway: OutboxGateway,
        uow: UnitOfWork,
        config: OutboxConfig,
    ) -> None:
        self.outbox_gateway = outbox_gateway
        self.uow = uow
        self.config = config

    async def __call__(self) -> None:
        deleted = await self.outbox_gateway.delete_published_before(
            self.config.retention_days
        )
        await self.uow.commit()
        logger.info(
            "Outbox retention purged delivered events",
            extra={"event_count": deleted},
        )
