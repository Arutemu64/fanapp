import asyncio
import contextlib
from dataclasses import replace

import pytest
from dishka import AsyncContainer
from procrastinate.jobs import Status
from sqlalchemy import delete, select, text, update
from sqlalchemy.ext.asyncio import AsyncSession, async_sessionmaker

from fanfan.adapters.config.scheduler import SchedulerConfig
from fanfan.adapters.db.config import DatabaseConfig
from fanfan.adapters.db.gateways.notifications import NotificationGateway
from fanfan.adapters.db.gateways.push_subscriptions import PushSubscriptionGateway
from fanfan.adapters.db.jobs import enqueue_job
from fanfan.adapters.db.models import NotificationORM
from fanfan.adapters.db.models.delivery import DeliveryORM
from fanfan.adapters.db.realtime import PostgresRealtimeGateway
from fanfan.adapters.db.uow import UnitOfWork
from fanfan.application.commands.notifications import CreateNotificationCommand
from fanfan.application.dto.realtime import SSEEventName, SSEMessage
from fanfan.application.interactors.notifications.delivery import (
    CreateNotification,
    CreateNotificationInput,
)
from fanfan.application.services.notification_fan_out import NotificationFanOut
from fanfan.core.events.base import Message
from fanfan.core.events.schedule import ScheduleChangeCreated
from fanfan.core.exceptions.notifications import NotificationRetryAfter
from fanfan.core.models.notification import NewNotification, Notification
from fanfan.core.models.user import User
from fanfan.core.vo.ids import PushSubscriptionId
from fanfan.core.vo.notification import NotificationType, generate_notification_id
from fanfan.core.vo.schedule_change import generate_schedule_change_id
from fanfan.main.worker import create_app
from fanfan.presentation.tasks import deliveries
from fanfan.presentation.tasks.schedules import recover, register_schedules
from tests.fakes.notifier import FakePushNotifier, FakeTelegramNotifier

pytestmark = [pytest.mark.asyncio, pytest.mark.integration]


def _command(user: User) -> CreateNotificationCommand:
    return CreateNotificationCommand(
        notification=NewNotification(
            id=generate_notification_id(),
            user_id=user.id,
            title="Title",
            body="private",
            type=NotificationType.MESSAGE,
            path=None,
            mailing_id=None,
        )
    )


async def test_realtime_batch_is_independent_of_delivery_channels(
    dishka_request: AsyncContainer, visitor: User, uow: UnitOfWork
) -> None:
    notification = _command(visitor).notification
    create = await dishka_request.get(CreateNotification)
    await create(CreateNotificationInput(notification=notification))
    batch = await uow.session.scalar(select(DeliveryORM.batch_id))
    assert batch is not None
    gateway = await dishka_request.get(NotificationGateway)
    items = await gateway.read_realtime_notifications(batch)
    assert [item.id for item in items] == [notification.id]

    await uow.session.execute(
        delete(DeliveryORM).where(DeliveryORM.channel == "telegram")
    )
    items = await gateway.read_realtime_notifications(batch)
    assert [item.id for item in items] == [notification.id]


async def test_worker_and_private_realtime(
    http_container: AsyncContainer, visitor: User, uow: UnitOfWork
) -> None:
    db = await http_container.get(DatabaseConfig)
    pool = await http_container.get(async_sessionmaker[AsyncSession])
    gateway = PostgresRealtimeGateway(db, pool)
    command = _command(visitor)
    app = create_app(db, http_container)
    register_schedules(app, http_container, SchedulerConfig(), "Europe/Moscow")
    async with (
        asyncio.timeout(15),
        contextlib.aclosing(gateway),
        gateway.subscribe(visitor.id) as private,
        gateway.subscribe() as public,
        app.open_async(),
    ):
        await uow.session.execute(
            text(
                """SELECT pg_notify('fanfan_live',
                '{"event":"notification_created","body":"fake"}')"""
            )
        )
        uow.enqueue(command)
        await uow.commit()
        await app.run_worker_async(wait=False, install_signal_handlers=False)
        await gateway.invalidate(SSEEventName.CONFIG_UPDATED)
        message = await anext(private)
        assert message.event_name == SSEEventName.NOTIFICATION_CREATED
        assert message.data["id"] == str(command.notification.id)
        assert message.data["body"] == "private"
        assert (await anext(public)).event_name == SSEEventName.CONFIG_UPDATED
        await gateway.invalidate(SSEEventName.SYNC_RUN_UPDATED)
        assert await anext(public) == SSEMessage(SSEEventName.SYNC_RUN_UPDATED)
        assert sorted(await uow.session.scalars(select(DeliveryORM.status))) == [
            "accepted",
            "skipped",
        ]
        assert (
            await uow.session.scalar(
                text(
                    "SELECT count(*) FROM jobstore.procrastinate_jobs "
                    "WHERE status IN ('failed','todo','doing')"
                )
            )
            == 0
        )


async def test_recovery_retries_only_the_failed_device(
    http_container: AsyncContainer,
    dishka_request: AsyncContainer,
    visitor: User,
    uow: UnitOfWork,
    monkeypatch: pytest.MonkeyPatch,
) -> None:
    subscriptions = await dishka_request.get(PushSubscriptionGateway)
    for n in range(2):
        await subscriptions.add(
            user_id=visitor.id,
            endpoint=f"https://example.org/{n}",
            p256dh="key",
            auth="token",
        )
    sent: list[PushSubscriptionId] = []

    async def send(
        self: FakePushNotifier,
        notification: Notification,
        *,
        device_id: PushSubscriptionId,
    ) -> None:
        sent.append(device_id)
        if len(sent) == 1:
            raise NotificationRetryAfter(retry_after=500)

    monkeypatch.setattr(FakePushNotifier, "send_notification", send)
    uow.enqueue(_command(visitor))
    await uow.commit()
    app = create_app(await http_container.get(DatabaseConfig), http_container)
    async with app.open_async(), asyncio.timeout(15):
        await app.run_worker_async(wait=False, install_signal_handlers=False)
        assert len(set(sent)) == 2
        await recover(app, http_container)
        assert (
            await uow.session.scalar(
                select(DeliveryORM.status).where(DeliveryORM.destination_id == sent[0])
            )
            == "retry"
        )
        await uow.session.execute(
            update(DeliveryORM)
            .where(DeliveryORM.status == "retry")
            .values(due_at=text("now()"))
        )
        await uow.commit()
        await recover(app, http_container)
        await app.run_worker_async(wait=False, install_signal_handlers=False)
        assert sent == [sent[0], sent[1], sent[0]]
        assert (
            await uow.session.scalars(
                select(DeliveryORM.status).where(DeliveryORM.channel == "push")
            )
        ).all() == ["accepted", "accepted"]


async def test_enqueue_failure_rolls_back_fan_out(
    uow: UnitOfWork,
    visitor: User,
    dishka_request: AsyncContainer,
    monkeypatch: pytest.MonkeyPatch,
) -> None:
    async def fail_after_enqueue(session: AsyncSession, message: Message) -> None:
        await enqueue_job(session, message)
        raise RuntimeError

    monkeypatch.setattr("fanfan.adapters.db.uow.enqueue_job", fail_after_enqueue)
    create = await dishka_request.get(CreateNotification)
    with pytest.raises(RuntimeError):
        await create(
            CreateNotificationInput(notification=_command(visitor).notification)
        )
    await uow.rollback()
    for model in (NotificationORM, DeliveryORM):
        assert await uow.session.scalar(select(model.id)) is None
    assert (
        await uow.session.scalar(text("SELECT id FROM jobstore.procrastinate_jobs"))
        is None
    )


async def test_large_fan_out_jobs_scale_by_chunk(
    http_container: AsyncContainer,
    dishka_request: AsyncContainer,
    uow: UnitOfWork,
    visitor: User,
) -> None:
    await uow.session.execute(
        text("""
        INSERT INTO users (id,number,username,avatar_seed,settings)
        SELECT uuidv7(),1000000+n,'burst_'||n,'seed_'||n,'{}'::jsonb
        FROM generate_series(1,1000) n
    """)
    )
    await uow.session.execute(
        text("""
        INSERT INTO push_subscriptions(id,user_id,endpoint,p256dh,auth)
        SELECT uuidv7(),id,'https://example.org/'||id,'key','token'
        FROM users WHERE username LIKE 'burst_%'
    """)
    )
    ids = await uow.session.scalars(
        text("SELECT id FROM users WHERE username LIKE 'burst_%'")
    )
    items = [
        replace(_command(visitor).notification, user_id=user_id) for user_id in ids
    ]
    fan_out = await dishka_request.get(NotificationFanOut)
    await fan_out(items)
    await fan_out(items)
    assert (
        await uow.session.scalar(
            text("SELECT count(*) FROM jobstore.procrastinate_jobs")
        )
        == 6
    )
    assert (
        await uow.session.scalar(text("SELECT count(*) FROM notification_deliveries"))
        == 3000
    )
    app = create_app(await http_container.get(DatabaseConfig), http_container)
    async with app.open_async(), asyncio.timeout(90):
        await app.run_worker_async(
            wait=False, install_signal_handlers=False, concurrency=4
        )
    rows = await uow.session.execute(
        text("""
        SELECT status,count(*) FROM notification_deliveries GROUP BY status
    """)
    )
    assert dict(rows.all()) == {
        "accepted": 2000,
        "skipped": 1000,
    }


async def test_worker_recovers_an_orphaned_job(
    http_container: AsyncContainer,
    visitor: User,
    uow: UnitOfWork,
) -> None:
    uow.enqueue(_command(visitor))
    await uow.commit()
    await uow.session.execute(
        text("""
        UPDATE jobstore.procrastinate_jobs SET status='doing',worker_id=NULL
    """)
    )
    await uow.commit()
    app = create_app(await http_container.get(DatabaseConfig), http_container)
    async with app.open_async():
        await recover(app, http_container)
        await recover(app, http_container)
    assert (
        await uow.session.scalars(
            text("SELECT status FROM jobstore.procrastinate_jobs")
        )
    ).all() == ["todo"]


async def test_overflow_closes_only_the_slow_stream(
    http_container: AsyncContainer,
) -> None:
    db = await http_container.get(DatabaseConfig)
    pool = await http_container.get(async_sessionmaker[AsyncSession])
    gateway = PostgresRealtimeGateway(db, pool)
    signal = SSEMessage(SSEEventName.SCHEDULE_UPDATED)
    async with (
        asyncio.timeout(10),
        contextlib.aclosing(gateway),
        gateway.subscribe() as slow,
        gateway.subscribe() as fast,
    ):
        for _ in range(65):
            await gateway.invalidate(SSEEventName.SCHEDULE_UPDATED)
            assert await anext(fast) == signal
        assert await anext(slow, None) is None


async def test_old_stream_cleanup_preserves_a_reconnected_stream(
    http_container: AsyncContainer,
    visitor: User,
) -> None:
    db = await http_container.get(DatabaseConfig)
    pool = await http_container.get(async_sessionmaker[AsyncSession])
    gateway = PostgresRealtimeGateway(db, pool)
    signal = SSEMessage(SSEEventName.SCHEDULE_UPDATED)
    async with (
        asyncio.timeout(10),
        contextlib.aclosing(gateway),
        contextlib.AsyncExitStack() as delayed_cleanup,
        gateway.subscribe() as observer,
    ):
        old = await delayed_cleanup.enter_async_context(gateway.subscribe(visitor.id))
        async with gateway.subscribe(visitor.id) as other:
            # Overflow both queues before either stream cleans up.
            for _ in range(65):
                await gateway.invalidate(SSEEventName.SCHEDULE_UPDATED)
                assert await anext(observer) == signal
            assert await anext(other, None) is None
            assert await anext(old, None) is None

        async with gateway.subscribe(visitor.id) as replacement:
            await delayed_cleanup.aclose()
            await gateway.invalidate(SSEEventName.SCHEDULE_UPDATED)
            assert await anext(observer) == signal
            async with asyncio.timeout(2):
                assert await anext(replacement) == signal


async def test_unknown_delivery_logs_searchable_fields(
    http_container: AsyncContainer,
    visitor: User,
    uow: UnitOfWork,
    monkeypatch: pytest.MonkeyPatch,
    caplog: pytest.LogCaptureFixture,
) -> None:
    async def fail(self: FakeTelegramNotifier, notification: Notification) -> None:
        raise TimeoutError

    # Alembic disables existing loggers when it loads the migration config.
    monkeypatch.setattr(deliveries.logger, "disabled", False)
    monkeypatch.setattr(FakeTelegramNotifier, "send_notification", fail)
    uow.enqueue(_command(visitor))
    await uow.commit()
    app = create_app(await http_container.get(DatabaseConfig), http_container)
    async with app.open_async(), asyncio.timeout(15):
        await app.run_worker_async(wait=False, install_signal_handlers=False)
    delivery_id = await uow.session.scalar(
        select(DeliveryORM.id).where(DeliveryORM.status == "ambiguous")
    )
    assert delivery_id is not None
    warnings = [
        record for record in caplog.records if record.name == deliveries.logger.name
    ]
    assert len(warnings) == 1
    assert warnings[0].getMessage() == "Unknown delivery outcome"
    assert vars(warnings[0])["delivery_id"] == str(delivery_id)
    assert vars(warnings[0])["error_type"] == "TimeoutError"


async def test_workers_serialize_schedule_reminders_but_allow_other_jobs(
    http_container: AsyncContainer,
    uow: UnitOfWork,
    visitor: User,
) -> None:
    first = ScheduleChangeCreated(schedule_change_id=generate_schedule_change_id())
    second = ScheduleChangeCreated(schedule_change_id=generate_schedule_change_id())
    for message in (first, second, _command(visitor)):
        await enqueue_job(uow.session, message)
    await uow.commit()

    app = create_app(await http_container.get(DatabaseConfig), http_container)
    async with app.open_async():
        jobs = app.job_manager
        worker = await jobs.register_worker()
        peer = await jobs.register_worker()
        current = await jobs.fetch_job(None, worker)
        assert current is not None
        assert current.task_kwargs["payload"] == first.model_dump(mode="json")

        # Hold the first handler open while another worker looks for work.
        other = await jobs.fetch_job(None, peer)
        assert other is not None
        assert other.task_name == CreateNotificationCommand.subject
        await jobs.finish_job(other, Status.SUCCEEDED, delete_job=False)
        assert await jobs.fetch_job(None, peer) is None

        await jobs.finish_job(current, Status.SUCCEEDED, delete_job=False)
        following = await jobs.fetch_job(None, peer)
        assert following is not None
        assert following.task_kwargs["payload"] == second.model_dump(mode="json")
