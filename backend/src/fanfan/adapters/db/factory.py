from sqlalchemy.ext.asyncio import (
    AsyncEngine,
    AsyncSession,
    async_sessionmaker,
    create_async_engine,
)

from fanfan.adapters.db.config import DatabaseConfig


def create_engine(config: DatabaseConfig) -> AsyncEngine:
    args = config.build_connect_args()
    args["options"] += " -c search_path=public,jobstore"
    return create_async_engine(
        url=config.build_connection_str(),
        echo=config.echo,
        pool_pre_ping=True,
        pool_size=config.pool_size,
        max_overflow=config.max_overflow,
        pool_recycle=config.pool_recycle,
        connect_args=args,
    )


def create_session_pool(engine: AsyncEngine) -> async_sessionmaker[AsyncSession]:
    return async_sessionmaker(
        bind=engine,
        expire_on_commit=False,
    )
