import asyncio
import contextlib
import logging
from collections.abc import AsyncGenerator, AsyncIterator
from typing import Literal, override
from uuid import UUID

import psycopg
from pydantic import BaseModel, ConfigDict, TypeAdapter, ValidationError
from sqlalchemy import func, select
from sqlalchemy.ext.asyncio import AsyncSession, async_sessionmaker

from fanfan.adapters.db.config import DatabaseConfig
from fanfan.adapters.db.gateways.notifications import NotificationGateway
from fanfan.adapters.db.models.delivery import DeliveryORM
from fanfan.application.dto.realtime import SSEEventName, SSEMessage
from fanfan.application.ports.realtime_gateway import RealtimeGateway
from fanfan.core.vo.notification import NotificationId
from fanfan.core.vo.sync import SyncRunStatus, SyncSource
from fanfan.core.vo.user import UserId

logger = logging.getLogger(__name__)


class _Signal(BaseModel):
    model_config = ConfigDict(extra="forbid", strict=True)


class _Batch(_Signal):
    batch_id: UUID


class _Invalidate(_Signal):
    event: Literal[SSEEventName.SCHEDULE_UPDATED, SSEEventName.CONFIG_UPDATED]


class _Sync(_Signal):
    event: Literal[SSEEventName.SYNC_RUN_UPDATED]
    source: SyncSource
    status: SyncRunStatus


_signals = TypeAdapter(_Batch | _Invalidate | _Sync)
type _Queue = asyncio.Queue[SSEMessage | None]


class PostgresRealtimeGateway(RealtimeGateway):
    """One lazy LISTEN connection per process. A gap forces clients to refetch."""

    def __init__(
        self, config: DatabaseConfig, pool: async_sessionmaker[AsyncSession]
    ) -> None:
        self.config = config
        self.pool = pool
        self.clients: dict[UserId | None, set[_Queue]] = {}
        self.ready = asyncio.Event()
        self.listener: asyncio.Task[None] | None = None

    @override
    async def publish(self, message: SSEMessage, user_id: UserId | None = None) -> None:
        if user_id is not None:
            msg = "Private notifications must be staged in a delivery batch"
            raise ValueError(msg)
        try:
            if message.event_name == SSEEventName.SYNC_RUN_UPDATED:
                signal = _Sync(
                    event=SSEEventName.SYNC_RUN_UPDATED,
                    source=SyncSource(message.data["source"]),
                    status=SyncRunStatus(message.data["status"]),
                )
            else:
                signal = _Invalidate.model_validate({"event": message.event_name})
            async with self.pool.begin() as session:
                await session.execute(
                    select(func.pg_notify("fanfan_live", signal.model_dump_json()))
                )
        except Exception:
            logger.exception("Could not publish realtime invalidation")

    @override
    @contextlib.asynccontextmanager
    async def subscribe(
        self, user_id: UserId | None = None
    ) -> AsyncGenerator[AsyncIterator[SSEMessage]]:
        if self.listener is None:
            self.listener = asyncio.create_task(self._listen())
        while not self.ready.is_set():
            await self.ready.wait()
        queue: _Queue = asyncio.Queue(maxsize=64)
        clients = self.clients.setdefault(user_id, set())
        clients.add(queue)
        try:
            yield self._messages(queue)
        finally:
            clients.discard(queue)
            # A reconnect may already have registered a replacement set.
            if not clients and self.clients.get(user_id) is clients:
                del self.clients[user_id]

    @staticmethod
    async def _messages(queue: _Queue) -> AsyncIterator[SSEMessage]:
        while (message := await queue.get()) is not None:
            yield message

    @staticmethod
    def _emit(queues: set[_Queue], message: SSEMessage | None) -> None:
        for queue in tuple(queues):
            if queue.full() or message is None:
                queues.discard(queue)
                while not queue.empty():
                    queue.get_nowait()
                queue.put_nowait(None)
            else:
                queue.put_nowait(message)

    async def _dispatch(self, payload: str) -> None:
        try:
            signal = _signals.validate_json(payload)
        except ValidationError:
            logger.warning("Ignoring invalid realtime signal")
            return
        if isinstance(signal, _Batch):
            # Neither the recipient nor the body is trusted to NOTIFY.
            if not self.clients:
                return
            async with self.pool() as session:
                ids = await session.scalars(
                    select(DeliveryORM.notification_id).where(
                        DeliveryORM.batch_id == signal.batch_id,
                        DeliveryORM.channel == "telegram",
                    )
                )
                notifications = await NotificationGateway(
                    session
                ).read_realtime_notifications([NotificationId(i) for i in ids])
            for item in notifications:
                if clients := self.clients.get(item.user_id):
                    self._emit(
                        clients,
                        SSEMessage(
                            SSEEventName.NOTIFICATION_CREATED,
                            item.model_dump(mode="json"),
                        ),
                    )
            return
        message = SSEMessage(
            signal.event, signal.model_dump(mode="json", exclude={"event"})
        )
        for clients in self.clients.values():
            self._emit(clients, message)

    async def _listen(self) -> None:
        delay = 1
        while True:
            try:
                async with await psycopg.AsyncConnection.connect(
                    self.config.psycopg_dsn(), autocommit=True, connect_timeout=5
                ) as conn:
                    await conn.execute("LISTEN fanfan_live")
                    self.ready.set()
                    delay = 1
                    await self._receive(conn)
            except Exception:
                logger.exception("Realtime listener disconnected")
            finally:
                self.ready.clear()
                for clients in self.clients.values():
                    self._emit(clients, None)
            await asyncio.sleep(delay)
            delay = min(30, delay * 2)

    async def aclose(self) -> None:
        if self.listener is not None:
            self.listener.cancel()
            with contextlib.suppress(asyncio.CancelledError):
                await self.listener

    async def _receive(self, conn: psycopg.AsyncConnection) -> None:
        while True:
            async for notice in conn.notifies(timeout=20, stop_after=100):
                await self._dispatch(notice.payload)
            async with asyncio.timeout(5):
                await conn.execute("SELECT 1")
