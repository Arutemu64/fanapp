import logging
from typing import Annotated, Literal

from pydantic import MISSING, BaseModel, Field

from fanfan.adapters.db.expiring.cooldown import Cooldown
from fanfan.adapters.db.gateways.social_identity import SocialIdentityGateway
from fanfan.adapters.db.gateways.users import UserGateway
from fanfan.adapters.db.uow import UnitOfWork
from fanfan.adapters.profanity.filter import ProfanityFilter
from fanfan.application.dto.input import InputModel
from fanfan.application.dto.user import CurrentUserDTO, UsernameSuggestionDTO
from fanfan.application.ports.notifier import TelegramNotifierPort
from fanfan.application.ports.vk_messages import VkMessagesPermission
from fanfan.application.services.current_user import CurrentUserProvider
from fanfan.application.services.user import UserService
from fanfan.core.exceptions.notifications import (
    NotificationRetryAfter,
    NotificationsCheckTooFast,
    TelegramBotBlocked,
    UserNotReachable,
    VkMessagesNotAllowed,
)
from fanfan.core.exceptions.rate_limit import CooldownActive
from fanfan.core.exceptions.users import (
    CannotRemoveLastSignInMethod,
    LinkInitiatorMismatch,
    SocialAccountLinkedToAnotherUser,
    SocialAccountNotLinked,
    UserAlreadyHasProviderLinked,
    UsernameAlreadyTaken,
    UsernameProfanity,
    UserNotFound,
)
from fanfan.core.models.notification import Notification
from fanfan.core.models.user import User
from fanfan.core.vo.fields import USERNAME_PATTERN
from fanfan.core.vo.notification import NotificationType, generate_notification_id
from fanfan.core.vo.social_identity import SocialProvider
from fanfan.core.vo.user import AVATAR_SEED_PATTERN, UserId, Username

logger = logging.getLogger(__name__)


class GetCurrentUser:
    def __init__(
        self,
        user_gateway: UserGateway,
        current_user_provider: CurrentUserProvider,
    ) -> None:
        self.user_gateway = user_gateway
        self.current_user_provider = current_user_provider

    async def __call__(self) -> CurrentUserDTO:
        current_user_id = await self.current_user_provider.require_user_id()
        user = await self.user_gateway.read_current_user(current_user_id)
        if user is None:
            raise UserNotFound
        return user


class UpdateCurrentUserInput(InputModel):
    username: (
        Annotated[str, Field(min_length=3, max_length=25, pattern=USERNAME_PATTERN)]
        | MISSING
    ) = MISSING
    avatar_seed: Annotated[str, Field(pattern=AVATAR_SEED_PATTERN)] | MISSING = MISSING


class UpdateCurrentUser:
    def __init__(
        self,
        current_user_provider: CurrentUserProvider,
        uow: UnitOfWork,
        user_gateway: UserGateway,
        profanity_filter: ProfanityFilter,
    ) -> None:
        self.current_user_provider = current_user_provider
        self.user_gateway = user_gateway
        self.uow = uow
        self.profanity_filter = profanity_filter

    async def _update_username(self, current_user: User, new_username: str) -> None:
        if self.profanity_filter.contains_profanity(new_username):
            raise UsernameProfanity
        user = await self.user_gateway.get_by_username(new_username)
        if user and (current_user.id != user.id):
            raise UsernameAlreadyTaken
        current_user.set_username(Username(new_username))

    async def __call__(self, data: UpdateCurrentUserInput) -> None:
        current_user = await self.current_user_provider.require_user(lock=True)
        data_to_update = data.model_dump(exclude_unset=True)
        user_updated_flag = False
        if (
            data_to_update.get("username")
            and data_to_update["username"] != current_user.username
        ):
            await self._update_username(current_user, data_to_update["username"])
            user_updated_flag = True
        avatar_seed = data_to_update.get("avatar_seed")
        if avatar_seed and avatar_seed != current_user.avatar_seed:
            current_user.set_avatar_seed(avatar_seed)
            user_updated_flag = True
        if user_updated_flag:
            await self.user_gateway.save(current_user)
            await self.uow.commit()


class SuggestUsername:
    def __init__(
        self,
        current_user_provider: CurrentUserProvider,
        user_service: UserService,
    ) -> None:
        self.current_user_provider = current_user_provider
        self.user_service = user_service

    async def __call__(self) -> UsernameSuggestionDTO:
        await self.current_user_provider.require_user_id()
        username = await self.user_service.generate_username()
        return UsernameSuggestionDTO(username=username)


# Switching a messenger on proves it can write, so only the off switch is here.
_ON_VIA_CONNECTIONS = (
    "Only `false`. Turn it on with `POST /me/connections/{provider}/notifications`."
)


class UpdateUserSettingsInput(InputModel):
    receive_all_announcements: bool | MISSING = MISSING
    receive_telegram_notifications: Literal[False] | MISSING = Field(
        default=MISSING, description=_ON_VIA_CONNECTIONS
    )
    receive_vk_notifications: Literal[False] | MISSING = Field(
        default=MISSING, description=_ON_VIA_CONNECTIONS
    )


class UpdateUserSettings:
    def __init__(
        self,
        user_gateway: UserGateway,
        current_user_provider: CurrentUserProvider,
        uow: UnitOfWork,
    ) -> None:
        self.user_gateway = user_gateway
        self.current_user_provider = current_user_provider
        self.uow = uow

    async def __call__(self, data: UpdateUserSettingsInput) -> None:
        data_to_update = data.model_dump()
        current_user = await self.current_user_provider.require_user(lock=True)
        current_user.update_settings(
            receive_all_announcements=data_to_update.get("receive_all_announcements"),
            receive_telegram_notifications=data_to_update.get(
                "receive_telegram_notifications"
            ),
            receive_vk_notifications=data_to_update.get("receive_vk_notifications"),
        )
        if data_to_update:
            await self.user_gateway.save(current_user)
            await self.uow.commit()


class LinkSocialAccountInput(BaseModel):
    provider: SocialProvider
    subject: str
    provider_user_id: int
    initiator_user_id: UserId


class LinkSocialAccount:
    """Attach a social identity to the current user, for any provider."""

    def __init__(
        self,
        user_gateway: UserGateway,
        social_identity_gateway: SocialIdentityGateway,
        uow: UnitOfWork,
        current_user_provider: CurrentUserProvider,
    ) -> None:
        self.social_identity_gateway = social_identity_gateway
        self.user_gateway = user_gateway
        self.uow = uow
        self.current_user_provider = current_user_provider

    async def __call__(self, data: LinkSocialAccountInput) -> None:
        # Serialize retries for the same provider until the identity is stored.
        current_user = await self.current_user_provider.require_user(lock=True)

        if current_user.id != data.initiator_user_id:
            logger.warning(
                "Social link refused: session changed mid-flow",
                extra={
                    "provider": data.provider.value,
                    "actor_id": str(current_user.id),
                    "initiator_id": str(data.initiator_user_id),
                },
            )
            raise LinkInitiatorMismatch

        current = await self.social_identity_gateway.get_by_provider(
            current_user.id, data.provider
        )
        if current is not None:
            if current.subject == data.subject:
                return
            raise UserAlreadyHasProviderLinked

        existing = await self.social_identity_gateway.get_by_subject(
            provider=data.provider, subject=data.subject
        )
        if existing is not None and existing.user_id != current_user.id:
            raise SocialAccountLinkedToAnotherUser

        await self.social_identity_gateway.add(
            user_id=current_user.id,
            provider=data.provider,
            subject=data.subject,
            provider_user_id=data.provider_user_id,
        )
        await self.uow.commit()
        logger.info(
            "Social account linked",
            extra={"provider": data.provider.value, "actor_id": str(current_user.id)},
        )


class UnlinkSocialAccountInput(BaseModel):
    provider: SocialProvider


class UnlinkSocialAccount:
    """Detach a social identity from the current user, for any provider."""

    def __init__(
        self,
        social_identity_gateway: SocialIdentityGateway,
        uow: UnitOfWork,
        current_user_provider: CurrentUserProvider,
    ) -> None:
        self.social_identity_gateway = social_identity_gateway
        self.uow = uow
        self.current_user_provider = current_user_provider

    async def __call__(self, data: UnlinkSocialAccountInput) -> None:
        # Serialize removals to preserve at least one sign-in method.
        current_user = await self.current_user_provider.require_user(lock=True)

        identity = await self.social_identity_gateway.get_by_provider(
            user_id=current_user.id,
            provider=data.provider,
        )
        if identity is None:
            return

        if current_user.email is None:
            linked_count = await self.social_identity_gateway.count_by_user(
                current_user.id
            )
            if linked_count <= 1:
                raise CannotRemoveLastSignInMethod

        await self.social_identity_gateway.delete(identity.id)
        await self.uow.commit()
        logger.info(
            "Social account unlinked",
            extra={"provider": data.provider.value, "actor_id": str(current_user.id)},
        )


# Each check spends a call from the community's API quota, shared with sending.
NOTIFICATIONS_CHECK_COOLDOWN_SECONDS = 3


class EnableVkNotifications:
    """Turn VK notifications on, but only once VK lets the community write."""

    def __init__(
        self,
        current_user_provider: CurrentUserProvider,
        social_identity_gateway: SocialIdentityGateway,
        user_gateway: UserGateway,
        vk_messages_permission: VkMessagesPermission,
        cooldown: Cooldown,
        uow: UnitOfWork,
    ) -> None:
        self.current_user_provider = current_user_provider
        self.social_identity_gateway = social_identity_gateway
        self.user_gateway = user_gateway
        self.vk_messages_permission = vk_messages_permission
        self.cooldown = cooldown
        self.uow = uow

    async def __call__(self) -> None:
        user_id = await self.current_user_provider.require_user_id()
        identity = await self.social_identity_gateway.get_by_provider(
            user_id=user_id, provider=SocialProvider.VK
        )
        if identity is None:
            raise SocialAccountNotLinked
        # Release the row locks before the network call.
        await self.uow.commit()

        claim = self.cooldown.claim(
            f"vk_messages_check:{user_id}", NOTIFICATIONS_CHECK_COOLDOWN_SECONDS
        )
        try:
            async with claim:
                allowed = await self.vk_messages_permission.is_allowed(
                    identity.provider_user_id
                )
        except CooldownActive as e:
            raise NotificationsCheckTooFast(retry_after=e.details["retry_after"]) from e
        if not allowed:
            raise VkMessagesNotAllowed

        user = await self.user_gateway.get_by_id(user_id, lock=True)
        if user is None:
            raise UserNotFound
        user.update_settings(receive_vk_notifications=True)
        await self.user_gateway.save(user)
        await self.uow.commit()
        logger.info("VK notifications switched on", extra={"user_id": str(user_id)})


def _confirmation(user_id: UserId) -> Notification:
    """Sent straight to the bot, never stored: it only proves the bot gets through."""
    return Notification(
        id=generate_notification_id(),
        user_id=user_id,
        title="Уведомления включены",
        body="Сюда будут приходить уведомления ФАН ФАН.",
        type=NotificationType.TEST,
        path="/profile/notifications",
        mailing_id=None,
        seen_at=None,
    )


class EnableTelegramNotifications:
    """Turn Telegram notifications on once a confirmation message gets through.

    Telegram has no way to ask whether a bot may write without writing, so the
    check is a real message the user asked for.
    """

    def __init__(
        self,
        current_user_provider: CurrentUserProvider,
        social_identity_gateway: SocialIdentityGateway,
        user_gateway: UserGateway,
        tg_notifier: TelegramNotifierPort,
        cooldown: Cooldown,
        uow: UnitOfWork,
    ) -> None:
        self.current_user_provider = current_user_provider
        self.social_identity_gateway = social_identity_gateway
        self.user_gateway = user_gateway
        self.tg_notifier = tg_notifier
        self.cooldown = cooldown
        self.uow = uow

    async def __call__(self) -> None:
        user_id = await self.current_user_provider.require_user_id()
        identity = await self.social_identity_gateway.get_by_provider(
            user_id=user_id, provider=SocialProvider.TELEGRAM
        )
        if identity is None:
            raise SocialAccountNotLinked

        claim = self.cooldown.claim(
            f"telegram_messages_check:{user_id}", NOTIFICATIONS_CHECK_COOLDOWN_SECONDS
        )
        # A failed check keeps its cooldown: the claim is given back only when
        # the block raises, so delivery failures are raised after leaving it.
        failure: Exception | None = None
        try:
            async with claim:
                failure = await self._send_confirmation(user_id)
        except CooldownActive as e:
            raise NotificationsCheckTooFast(retry_after=e.details["retry_after"]) from e
        if failure is not None:
            raise failure

        # The notifier committed mid-send, so re-read the user before saving.
        user = await self.user_gateway.get_by_id(user_id, lock=True)
        if user is None:
            raise UserNotFound
        user.update_settings(receive_telegram_notifications=True)
        await self.user_gateway.save(user)
        await self.uow.commit()
        logger.info(
            "Telegram notifications switched on", extra={"user_id": str(user_id)}
        )

    async def _send_confirmation(self, user_id: UserId) -> Exception | None:
        """Send the confirmation; return the public error instead of raising it."""
        try:
            await self.tg_notifier.send_notification(_confirmation(user_id))
        except NotificationRetryAfter as e:
            return NotificationsCheckTooFast(retry_after=e.retry_after)
        except UserNotReachable:
            return TelegramBotBlocked()
        return None
