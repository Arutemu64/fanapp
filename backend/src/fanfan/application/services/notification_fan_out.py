import itertools
from collections.abc import Sequence
from uuid import uuid7

from fanfan.adapters.db.gateways.deliveries import DeliveryGateway
from fanfan.adapters.db.gateways.mailings import MailingGateway
from fanfan.adapters.db.gateways.notifications import NotificationGateway
from fanfan.adapters.db.uow import UnitOfWork
from fanfan.adapters.html.sanitizer import HtmlSanitizer
from fanfan.application.commands.notifications import DeliverBatchCommand
from fanfan.core.exceptions.notifications import MailingNotFound
from fanfan.core.models.notification import NewNotification, Notification
from fanfan.core.vo.ids import MailingId
from fanfan.core.vo.notification import MailingStatus

_CHUNK_SIZE = 500


class NotificationFanOut:
    """Store the complete audience and its delivery jobs in one transaction."""

    def __init__(
        self,
        mailing_gateway: MailingGateway,
        notification_gateway: NotificationGateway,
        html_sanitizer: HtmlSanitizer,
        deliveries: DeliveryGateway,
        uow: UnitOfWork,
    ) -> None:
        self.mailing_gateway = mailing_gateway
        self.notification_gateway = notification_gateway
        self.html_sanitizer = html_sanitizer
        self.deliveries = deliveries
        self.uow = uow

    async def __call__(
        self,
        notifications: Sequence[NewNotification],
        *,
        mailing_id: MailingId | None = None,
    ) -> None:
        if any(n.mailing_id != mailing_id for n in notifications):
            msg = "A fan-out delivers the notifications of one mailing"
            raise ValueError(msg)
        mailing = None
        if mailing_id is not None:
            mailing = await self.mailing_gateway.get(mailing_id)
            if mailing is None:
                raise MailingNotFound
            mailing.ensure_active()
            if mailing.status != MailingStatus.PENDING:
                await self.uow.rollback()
                return
        for chunk in itertools.batched(notifications, _CHUNK_SIZE, strict=False):
            await self._stage(chunk)
        if mailing is not None:
            mailing.finish(len(notifications))
            await self.mailing_gateway.save(mailing)
        await self.uow.commit()

    def _to_model(self, notification: NewNotification) -> Notification:
        return Notification(
            id=notification.id,
            user_id=notification.user_id,
            title=notification.title,
            body=self.html_sanitizer.sanitize(notification.body),
            type=notification.type,
            path=notification.path,
            mailing_id=notification.mailing_id,
            seen_at=None,
            event_id=notification.event_id,
        )

    async def _stage(self, chunk: Sequence[NewNotification]) -> None:
        inserted = await self.notification_gateway.add_many(
            [self._to_model(item) for item in chunk]
        )
        if inserted:
            batch_id = uuid7()
            channels = await self.deliveries.stage(
                batch_id,
                {item.id: item.user_id for item in chunk if item.id in inserted},
            )
            for channel in channels:
                self.uow.enqueue(
                    DeliverBatchCommand(batch_id=batch_id, channel=channel)
                )
