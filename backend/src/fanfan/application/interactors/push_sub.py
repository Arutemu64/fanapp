from pydantic import BaseModel, Field

from fanfan.adapters.db.gateways.push_subscriptions import PushSubscriptionGateway
from fanfan.adapters.db.gateways.users import UserGateway
from fanfan.adapters.db.uow import UnitOfWork
from fanfan.application.dto.input import InputModel
from fanfan.application.services.current_user import CurrentUserProvider
from fanfan.core.exceptions.base import AccessDenied
from fanfan.core.exceptions.push_sub import PushSubscriptionNotFound

PUSH_ENDPOINT_MAX_LENGTH = 2048
PUSH_KEY_MAX_LENGTH = 256


class CreatePushSubscriptionInput(InputModel):
    endpoint: str = Field(max_length=PUSH_ENDPOINT_MAX_LENGTH)
    p256dh: str = Field(max_length=PUSH_KEY_MAX_LENGTH)
    auth: str = Field(max_length=PUSH_KEY_MAX_LENGTH)


class CreatePushSubscription:
    def __init__(
        self,
        push_sub_gateway: PushSubscriptionGateway,
        user_gateway: UserGateway,
        current_user_provider: CurrentUserProvider,
        uow: UnitOfWork,
    ) -> None:
        self.user_gateway = user_gateway
        self.push_sub_gateway = push_sub_gateway
        self.current_user_provider = current_user_provider
        self.uow = uow

    async def __call__(self, data: CreatePushSubscriptionInput) -> None:
        current_user = await self.current_user_provider.require_user()
        await self.push_sub_gateway.add(
            user_id=current_user.id,
            endpoint=data.endpoint,
            p256dh=data.p256dh,
            auth=data.auth,
        )
        await self.uow.commit()


class CheckPushSubscriptionInput(InputModel):
    endpoint: str = Field(max_length=PUSH_ENDPOINT_MAX_LENGTH)


class CheckPushSubscriptionOutput(BaseModel):
    subscribed: bool


class CheckPushSubscription:
    def __init__(
        self,
        push_sub_gateway: PushSubscriptionGateway,
        current_user_provider: CurrentUserProvider,
    ) -> None:
        self.current_user_provider = current_user_provider
        self.push_sub_gateway = push_sub_gateway

    async def __call__(
        self, data: CheckPushSubscriptionInput
    ) -> CheckPushSubscriptionOutput:
        current_user_id = await self.current_user_provider.require_user_id()
        subscribed = await self.push_sub_gateway.exists_for_user(
            current_user_id, data.endpoint
        )
        return CheckPushSubscriptionOutput(subscribed=subscribed)


class DeletePushSubscriptionInput(InputModel):
    endpoint: str = Field(max_length=PUSH_ENDPOINT_MAX_LENGTH)


class DeletePushSubscription:
    def __init__(
        self,
        push_sub_gateway: PushSubscriptionGateway,
        current_user_provider: CurrentUserProvider,
        uow: UnitOfWork,
    ) -> None:
        self.uow = uow
        self.current_user_provider = current_user_provider
        self.push_sub_gateway = push_sub_gateway

    async def __call__(self, data: DeletePushSubscriptionInput) -> None:
        current_user_id = await self.current_user_provider.require_user_id()
        push_sub = await self.push_sub_gateway.get_by_endpoint(data.endpoint)
        if push_sub is None:
            raise PushSubscriptionNotFound
        if push_sub.user_id != current_user_id:
            raise AccessDenied
        await self.push_sub_gateway.delete(push_sub.id)
        await self.uow.commit()
