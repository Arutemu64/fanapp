import logging

from dishka import Provider, Scope, from_context, provide
from pydantic_extra_types.timezone_name import TimeZoneName

from fanfan.adapters.config.models import EnvConfig
from fanfan.application.dto.settings import PublicDeploymentDTO, PublicNotificationsDTO
from fanfan.main.generate_vapid import derive_public_key, verify_public_key
from fanfan.presentation.web.config import WebConfig


class ConfigProvider(Provider):
    """Root config plus the cross-cutting slices consumed app-wide.

    Domain-specific slices are unpacked by the provider that owns the domain
    (mail -> MailProvider, push -> PushProvider, ...),
    so a factory never depends on the whole EnvConfig aggregate. Only genuinely
    cross-cutting leaves (web, debug, timezone) stay here alongside the root.
    """

    scope = Scope.APP

    config = from_context(provides=EnvConfig)

    @provide
    def get_web_config(self, config: EnvConfig) -> WebConfig:
        return config.web

    @provide
    def get_timezone(self, config: EnvConfig) -> TimeZoneName:
        return config.timezone

    @provide
    def get_deployment(self, config: EnvConfig) -> PublicDeploymentDTO:
        bot = config.bot
        vk = config.vk
        telegram_enabled = bot is not None and bot.notifications_ready
        vk_enabled = vk is not None and vk.notifications_ready
        try:
            _, key = derive_public_key(config.push.private_key_path)
            verify_public_key(config.push.public_key_path, key)
        except OSError, ValueError, TypeError:
            logging.getLogger(__name__).warning(
                "VAPID keys unavailable. Push enrollment disabled."
            )
            key = None
        return PublicDeploymentDTO(
            timezone=config.timezone,
            notifications=PublicNotificationsDTO(
                vapid_public_key=key,
                telegram_enabled=telegram_enabled,
                telegram_bot_username=bot.username
                if bot and telegram_enabled
                else None,
                vk_enabled=vk_enabled,
                vk_group_id=vk.group_id if vk and vk_enabled else None,
            ),
        )
