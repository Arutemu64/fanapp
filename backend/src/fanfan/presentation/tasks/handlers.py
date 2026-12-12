from datetime import datetime
from typing import Any

import sentry_sdk
from dishka import AsyncContainer
from procrastinate import App, JobContext, RetryStrategy

from fanfan.application.commands.notifications import (
    CancelMailingCommand,
    CreateNotificationCommand,
    DeliverBatchCommand,
    ProcessBroadcastCommand,
)
from fanfan.application.commands.sync import RunSyncCommand
from fanfan.application.interactors.notifications.delivery import (
    CreateNotification,
    CreateNotificationInput,
)
from fanfan.application.interactors.notifications.mailings import (
    DeleteMailingNotifications,
    DeleteMailingNotificationsInput,
    ProcessBroadcast,
    ProcessBroadcastInput,
)
from fanfan.application.interactors.notifications.schedule import (
    SendScheduleChangeNotifications,
    SendScheduleChangeNotificationsInput,
)
from fanfan.application.interactors.schedule import PublishScheduleUpdated
from fanfan.application.interactors.sync import ExecuteCosplaySync, ExecuteTicketsSync
from fanfan.core.events.base import Message
from fanfan.core.events.schedule import ScheduleChangeCreated, ScheduleChangeUndone
from fanfan.core.exceptions.schedule import ScheduleChangeNotFound
from fanfan.core.vo.sync import SyncSource
from fanfan.presentation.tasks.deliveries import deliver_batch

MESSAGE_TYPES = (
    CreateNotificationCommand,
    CancelMailingCommand,
    ProcessBroadcastCommand,
    DeliverBatchCommand,
    RunSyncCommand,
    ScheduleChangeCreated,
    ScheduleChangeUndone,
)
_MAX_RETRIES = 4


async def _dispatch(
    scope: AsyncContainer, message: Message, occurred_at: datetime, *, last: bool
) -> None:
    if isinstance(message, CreateNotificationCommand):
        await (await scope.get(CreateNotification))(
            CreateNotificationInput(notification=message.notification)
        )
    elif isinstance(message, ProcessBroadcastCommand):
        await _broadcast(scope, message, last=last)
    elif isinstance(message, ScheduleChangeCreated):
        await _schedule(scope, message, occurred_at, last=last)
    elif isinstance(message, (ScheduleChangeUndone, CancelMailingCommand)):
        if message.mailing_id:
            await (await scope.get(DeleteMailingNotifications))(
                DeleteMailingNotificationsInput(mailing_id=message.mailing_id)
            )
        if isinstance(message, ScheduleChangeUndone):
            await (await scope.get(PublishScheduleUpdated))()
    elif isinstance(message, RunSyncCommand):
        executor = await scope.get(
            ExecuteCosplaySync
            if message.source == SyncSource.COSPLAY2
            else ExecuteTicketsSync
        )
        await executor(run_id=message.sync_run_id)
    else:
        raise TypeError(type(message))


def register_handlers(app: App, container: AsyncContainer) -> None:
    messages = {model.subject: model for model in MESSAGE_TYPES}

    async def handle(
        context: JobContext,
        *,
        payload: dict[str, Any],
        occurred_at: str,
        trace_headers: dict[str, str],
    ) -> None:
        name = context.job.task_name
        with sentry_sdk.isolation_scope():
            sentry_sdk.continue_trace(trace_headers)
            with sentry_sdk.start_span(
                name=name, attributes={"sentry.op": "queue.process"}
            ):
                await execute(
                    context, messages[name].model_validate(payload), occurred_at
                )

    async def execute(context: JobContext, message: Message, occurred_at: str) -> None:
        if isinstance(message, DeliverBatchCommand):
            await deliver_batch(container, message)
        else:
            async with container() as scope:
                await _dispatch(
                    scope,
                    message,
                    datetime.fromisoformat(occurred_at),
                    last=context.job.attempts >= _MAX_RETRIES,
                )

    for name in messages:
        app.task(
            name=name,
            pass_context=True,
            retry=RetryStrategy(max_attempts=_MAX_RETRIES, exponential_wait=3),
        )(handle)


async def _broadcast(
    scope: AsyncContainer, message: ProcessBroadcastCommand, *, last: bool
) -> None:
    broadcast = await scope.get(ProcessBroadcast)
    try:
        await broadcast(ProcessBroadcastInput.model_validate(message.model_dump()))
    except ScheduleChangeNotFound:
        # Undo can delete the change before its original job starts.
        return
    except Exception:
        if last:
            await broadcast.abandon(message.mailing_id)
        raise


async def _schedule(
    scope: AsyncContainer,
    message: ScheduleChangeCreated,
    occurred_at: datetime,
    *,
    last: bool,
) -> None:
    notify = await scope.get(SendScheduleChangeNotifications)
    try:
        await (await scope.get(PublishScheduleUpdated))()
        await notify(
            SendScheduleChangeNotificationsInput(
                schedule_change_id=message.schedule_change_id,
                occurred_at=occurred_at,
            )
        )
    except ScheduleChangeNotFound:
        # Undo can delete the change before its original job starts.
        return
    except Exception:
        if last:
            await notify.abandon(message.schedule_change_id)
        raise
