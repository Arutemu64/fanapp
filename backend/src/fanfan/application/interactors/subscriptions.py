import logging
from typing import Annotated

from pydantic import BaseModel, Field

from fanfan.adapters.db.gateways.schedule_entries import ScheduleEntryGateway
from fanfan.adapters.db.gateways.subscriptions import SubscriptionGateway
from fanfan.adapters.db.gateways.users import UserGateway
from fanfan.adapters.db.uow import UnitOfWork
from fanfan.application.dto.input import InputModel
from fanfan.application.dto.subscription import SubscriptionFullDTO
from fanfan.application.services.current_user import CurrentUserProvider
from fanfan.core.exceptions.base import AccessDenied
from fanfan.core.exceptions.schedule import EventNotFound
from fanfan.core.exceptions.subscriptions import SubscriptionNotFound
from fanfan.core.models.subscription import Subscription
from fanfan.core.vo.ids import SubscriptionId, generate_subscription_id
from fanfan.core.vo.schedule_entry import ScheduleEntryId

logger = logging.getLogger(__name__)


class CreateSubscriptionInput(InputModel):
    event_id: ScheduleEntryId
    lead_minutes: Annotated[int, Field(ge=1, le=240)]


class CreateSubscriptionOutput(BaseModel):
    subscription_id: SubscriptionId


class CreateSubscription:
    def __init__(
        self,
        subscription_gateway: SubscriptionGateway,
        user_gateway: UserGateway,
        current_user_provider: CurrentUserProvider,
        schedule_gateway: ScheduleEntryGateway,
        uow: UnitOfWork,
    ) -> None:
        self.subscription_gateway = subscription_gateway
        self.user_gateway = user_gateway
        self.schedule_gateway = schedule_gateway
        self.current_user_provider = current_user_provider
        self.uow = uow

    async def __call__(
        self,
        data: CreateSubscriptionInput,
    ) -> CreateSubscriptionOutput:
        current_user = await self.current_user_provider.require_user()
        if await self.schedule_gateway.get_event(data.event_id) is None:
            raise EventNotFound
        subscription = Subscription(
            id=generate_subscription_id(),
            user_id=current_user.id,
            event_id=data.event_id,
            lead_minutes=data.lead_minutes,
        )
        await self.subscription_gateway.add(subscription)
        await self.uow.commit()
        logger.info(
            "Subscription created",
            extra={
                "subscription_id": str(subscription.id),
                "actor_id": str(current_user.id),
                "event_id": str(subscription.event_id),
            },
        )
        return CreateSubscriptionOutput(subscription_id=subscription.id)


class DeleteSubscriptionInput(BaseModel):
    subscription_id: SubscriptionId


class DeleteSubscription:
    def __init__(
        self,
        subscription_gateway: SubscriptionGateway,
        user_gateway: UserGateway,
        current_user_provider: CurrentUserProvider,
        uow: UnitOfWork,
    ) -> None:
        self.subscription_gateway = subscription_gateway
        self.user_gateway = user_gateway
        self.current_user_provider = current_user_provider
        self.uow = uow

    async def __call__(self, data: DeleteSubscriptionInput) -> None:
        current_user = await self.current_user_provider.require_user()
        subscription = await self.subscription_gateway.get_by_id(
            subscription_id=data.subscription_id
        )
        if subscription is None:
            raise SubscriptionNotFound
        if subscription.user_id != current_user.id:
            raise AccessDenied
        await self.subscription_gateway.delete(subscription)
        await self.uow.commit()
        logger.info(
            "Subscription deleted",
            extra={
                "subscription_id": str(subscription.id),
                "actor_id": str(current_user.id),
            },
        )


class ListSubscriptionsOutput(BaseModel):
    subscriptions: list[SubscriptionFullDTO]


class ListSubscriptions:
    def __init__(
        self,
        subscription_gateway: SubscriptionGateway,
        current_user_provider: CurrentUserProvider,
    ) -> None:
        self.subscription_gateway = subscription_gateway
        self.current_user_provider = current_user_provider

    async def __call__(self) -> ListSubscriptionsOutput:
        current_user_id = await self.current_user_provider.require_user_id()
        subscriptions = await self.subscription_gateway.read_subscriptions_by_user(
            current_user_id
        )
        return ListSubscriptionsOutput(subscriptions=subscriptions)
