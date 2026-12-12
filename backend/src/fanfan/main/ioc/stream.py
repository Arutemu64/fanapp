from collections.abc import AsyncIterator

from dishka import Provider, Scope, provide
from sqlalchemy.ext.asyncio import AsyncSession, async_sessionmaker

from fanfan.adapters.db.config import DatabaseConfig
from fanfan.adapters.db.realtime import PostgresRealtimeGateway
from fanfan.application.ports.realtime_gateway import RealtimeGateway


class StreamProvider(Provider):
    @provide(scope=Scope.APP)
    async def get_realtime(
        self, config: DatabaseConfig, pool: async_sessionmaker[AsyncSession]
    ) -> AsyncIterator[RealtimeGateway]:
        gateway = PostgresRealtimeGateway(config, pool)
        try:
            yield gateway
        finally:
            await gateway.aclose()
