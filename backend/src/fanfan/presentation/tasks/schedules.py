from collections.abc import Awaitable, Callable

from dishka import AsyncContainer
from procrastinate import App, RetryStrategy

from fanfan.adapters.config.scheduler import SchedulerConfig
from fanfan.adapters.db.gateways.deliveries import DeliveryGateway
from fanfan.adapters.db.uow import UnitOfWork
from fanfan.application.interactors.auth.login import PurgeExpiredState
from fanfan.application.interactors.notifications.feed import PurgeNotifications
from fanfan.application.interactors.sync import ExecuteCosplaySync, ExecuteTicketsSync


async def recover(app: App, container: AsyncContainer) -> None:
    for job in await app.job_manager.get_stalled_jobs(seconds_since_heartbeat=90):
        await app.job_manager.retry_job(job)
    async with container() as scope:
        uow = await scope.get(UnitOfWork)
        for command in await (await scope.get(DeliveryGateway)).due_batches():
            uow.enqueue(command)
        await uow.commit()


def register_schedules(
    app: App, container: AsyncContainer, config: SchedulerConfig, timezone: str
) -> None:
    def schedule(
        name: str, cron: str | None, run: Callable[[], Awaitable[None]]
    ) -> None:
        async def tick(timestamp: int) -> None:
            await run()

        task = app.task(
            name=name,
            lock=None if name == "maintenance.recover" else name,
            priority=20,
            retry=RetryStrategy(max_attempts=2, wait=10),
        )(tick)
        if cron:
            app.periodic(cron=cron, tzinfo=timezone)(task)

    def invoke(
        interactor: type[
            ExecuteTicketsSync
            | ExecuteCosplaySync
            | PurgeNotifications
            | PurgeExpiredState
        ],
    ) -> Callable[[], Awaitable[None]]:
        async def run() -> None:
            async with container() as scope:
                await (await scope.get(interactor))()

        return run

    async def cleanup() -> None:
        await app.job_manager.delete_old_jobs(
            nb_hours=24 * 7,
            include_failed=True,
            include_cancelled=True,
            include_aborted=True,
        )

    schedule("maintenance.recover", "* * * * *", lambda: recover(app, container))
    schedule("maintenance.jobs", config.job_retention_cron, cleanup)
    schedule(
        "maintenance.notifications",
        config.notification_retention_cron,
        invoke(PurgeNotifications),
    )
    schedule(
        "maintenance.expired_state",
        config.expired_state_retention_cron,
        invoke(PurgeExpiredState),
    )
    schedule("sync.tcloud", config.sync_tcloud_cron, invoke(ExecuteTicketsSync))
    schedule("sync.cosplay2", config.sync_cosplay2_cron, invoke(ExecuteCosplaySync))

    # Validate on startup. A bad expression must not leave the worker healthy
    # while its periodic deferrer fails in a background coroutine.
    for entry in app.periodic_registry.periodic_tasks.values():
        entry.croniter.get_next()
