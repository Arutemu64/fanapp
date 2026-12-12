from datetime import UTC, datetime

from procrastinate import App, PsycopgConnector
from sqlalchemy.ext.asyncio import AsyncSession

from fanfan.adapters.debug.tracing import current_trace_headers
from fanfan.application.commands.notifications import DeliverBatchCommand
from fanfan.core.events.base import Message
from fanfan.core.events.schedule import ScheduleChangeCreated

# Producer only. An external connection avoids a second pool and transaction.
_producer = App(connector=PsycopgConnector())


def _execution_lock(message: Message) -> str | None:
    if isinstance(message, ScheduleChangeCreated):
        # Each change must see reminder markers committed by the previous one.
        return ScheduleChangeCreated.subject
    if isinstance(message, DeliverBatchCommand):
        return f"deliver:{message.batch_id}:{message.channel}"
    return None


async def enqueue_job(session: AsyncSession, message: Message) -> None:
    # Acquire inside the current savepoint. Reusing an earlier raw connection
    # bypasses SQLAlchemy's lazy SAVEPOINT creation.
    conn = await session.connection()
    driver = (await conn.get_raw_connection()).driver_connection
    is_delivery = isinstance(message, DeliverBatchCommand)
    job = _producer.configure_task(
        message.subject,
        connection=driver,
        queue="delivery" if is_delivery else "default",
        lock=_execution_lock(message),
        priority=0 if is_delivery else 10,
    )
    await job.defer_async(
        payload=message.model_dump(mode="json"),
        occurred_at=datetime.now(UTC).isoformat(),
        trace_headers={**current_trace_headers()},
    )
