from datetime import UTC, datetime

from procrastinate import App, PsycopgConnector
from sqlalchemy.ext.asyncio import AsyncSession

from fanfan.adapters.debug.tracing import current_trace_headers
from fanfan.application.commands.notifications import DeliverBatchCommand
from fanfan.core.events.base import Message

# Producer only. An external connection avoids a second pool and transaction.
_producer = App(connector=PsycopgConnector())


async def enqueue_job(session: AsyncSession, message: Message) -> None:
    # Acquire inside the current savepoint. Reusing an earlier raw connection
    # bypasses SQLAlchemy's lazy SAVEPOINT creation.
    conn = await session.connection()
    driver = (await conn.get_raw_connection()).driver_connection
    queue = "delivery" if isinstance(message, DeliverBatchCommand) else "default"
    lock = (
        f"deliver:{message.batch_id}:{message.channel}"
        if isinstance(message, DeliverBatchCommand)
        else None
    )
    job = _producer.configure_task(
        message.subject,
        connection=driver,
        queue=queue,
        lock=lock,
        priority=0 if lock else 10,
    )
    await job.defer_async(
        payload=message.model_dump(mode="json"),
        occurred_at=datetime.now(UTC).isoformat(),
        trace_headers={**current_trace_headers()},
    )
