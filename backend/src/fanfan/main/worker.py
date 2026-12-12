import asyncio

from dishka import AsyncContainer
from procrastinate import App, PsycopgConnector

from fanfan.adapters.config.parsers import get_config
from fanfan.adapters.db.config import DatabaseConfig
from fanfan.adapters.db.event_loop import loop_factory
from fanfan.main.common import init
from fanfan.main.di import create_system_container
from fanfan.presentation.tasks.handlers import register_handlers
from fanfan.presentation.tasks.schedules import register_schedules


def create_app(db: DatabaseConfig, container: AsyncContainer) -> App:
    kwargs = db.build_connect_args()
    kwargs["options"] += " -c search_path=jobstore,public"
    app = App(
        connector=PsycopgConnector(
            conninfo=db.psycopg_dsn(), kwargs=kwargs, min_size=1, max_size=5
        )
    )
    register_handlers(app, container)
    return app


async def run() -> None:
    config = get_config()
    init("worker", config)
    container = create_system_container(config)
    try:
        app = create_app(config.db, container)
        register_schedules(app, container, config.scheduler, config.timezone)
        async with app.open_async():
            await app.run_worker_async(concurrency=4, shutdown_graceful_timeout=15)
    finally:
        await container.close()


def main() -> None:
    asyncio.run(run(), loop_factory=loop_factory())


if __name__ == "__main__":
    main()
