import asyncio
import logging

from dishka import AsyncContainer

from fanfan.adapters.db.gateways.deliveries import (
    DELIVERY_LEASE,
    MAX_ATTEMPTS,
    Claim,
    DeliveryGateway,
)
from fanfan.adapters.db.uow import UnitOfWork
from fanfan.application.commands.notifications import DeliverBatchCommand
from fanfan.application.interactors.notifications.delivery import (
    SendNotification,
    SendNotificationInput,
)
from fanfan.core.exceptions.notifications import (
    MailingAlreadyCancelled,
    MailingNotFound,
    NotificationChannelUnavailable,
    NotificationExpired,
    NotificationNotFound,
    NotificationRetryAfter,
    NotificationSuperseded,
    UserNotReachable,
)
from fanfan.core.vo.ids import PushSubscriptionId
from fanfan.core.vo.notification import DeliveryChannel, DeliveryStatus

logger = logging.getLogger(__name__)

_CLAIM_SIZE = 4
# Leave time to record a timeout before another worker can reclaim the send.
_SETTLEMENT_MARGIN_SECONDS = 30
_SEND_TIMEOUT_SECONDS = DELIVERY_LEASE.total_seconds() - _SETTLEMENT_MARGIN_SECONDS


async def _send(scope: AsyncContainer, channel: DeliveryChannel, claim: Claim) -> None:
    sender = await scope.get(SendNotification)
    data = SendNotificationInput(
        notification_id=claim.notification_id,
        device_id=PushSubscriptionId(claim.destination_id)
        if channel == DeliveryChannel.PUSH
        else None,
    )
    if channel == DeliveryChannel.PUSH:
        await sender.send_notification_to_push(data)
    elif channel == DeliveryChannel.TELEGRAM:
        await sender.send_notification_to_telegram(data)
    else:
        await sender.send_notification_to_vk(data)


async def _deliver(
    container: AsyncContainer, channel: DeliveryChannel, claim: Claim
) -> None:
    status = DeliveryStatus.ACCEPTED
    retry_in = None
    error = None
    try:
        async with container() as scope, asyncio.timeout(_SEND_TIMEOUT_SECONDS):
            await _send(scope, channel, claim)
    except (
        UserNotReachable,
        NotificationExpired,
        NotificationSuperseded,
        NotificationNotFound,
        MailingAlreadyCancelled,
        MailingNotFound,
    ) as exc:
        status = DeliveryStatus.SKIPPED
        error = type(exc).__name__
    except NotificationChannelUnavailable as exc:
        status = DeliveryStatus.FAILED
        error = type(exc).__name__
    except NotificationRetryAfter as exc:
        status = DeliveryStatus.FAILED
        error = type(exc).__name__
        if claim.attempts < MAX_ATTEMPTS:
            status = DeliveryStatus.RETRY
            retry_in = max(2**claim.attempts, exc.retry_after)
    except Exception as exc:  # noqa: BLE001 - record unknown provider outcomes
        # The provider might have accepted a request before the connection died.
        status = DeliveryStatus.AMBIGUOUS
        error = type(exc).__name__
        logger.warning(
            "Unknown delivery outcome",
            extra={"delivery_id": str(claim.id), "error_type": error},
        )
        if claim.attempts < MAX_ATTEMPTS:
            retry_in = 10 * 2**claim.attempts
    async with container() as scope:
        gateway = await scope.get(DeliveryGateway)
        await gateway.settle(claim, status, error=error, retry_in=retry_in)
        await (await scope.get(UnitOfWork)).commit()


async def deliver_batch(
    container: AsyncContainer, command: DeliverBatchCommand
) -> None:
    while True:
        async with container() as scope:
            gateway = await scope.get(DeliveryGateway)
            claims = await gateway.claim(command, limit=_CLAIM_SIZE)
            await (await scope.get(UnitOfWork)).commit()
        if not claims:
            return
        async with asyncio.TaskGroup() as group:
            for claim in claims:
                group.create_task(_deliver(container, command.channel, claim))
