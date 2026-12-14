import logging
from enum import StrEnum

from pydantic import Field, model_validator
from pydantic_extra_types.timezone_name import TimeZoneName
from pydantic_settings import BaseSettings, SettingsConfigDict

from fanfan.adapters.api.cosplay2.config import Cosplay2Config
from fanfan.adapters.api.ticketscloud.config import TCloudConfig
from fanfan.adapters.captcha.config import AltchaConfig
from fanfan.adapters.config.scheduler import SchedulerConfig
from fanfan.adapters.db.config import DatabaseConfig
from fanfan.adapters.debug.config import DebugConfig
from fanfan.adapters.mail.config import MailConfig
from fanfan.adapters.push.config import PushConfig
from fanfan.adapters.tgbot.config import TelegramConfig
from fanfan.adapters.vk.config import VkConfig
from fanfan.application.interactors.notifications.delivery import NotificationConfig
from fanfan.core.vo.social_identity import SocialProvider
from fanfan.presentation.web.config import WebConfig
from fanfan.presentation.web.festengine.config import FestEngineConfig

MIN_SECRET_LENGTH = 32


class Environment(StrEnum):
    """Deployment environment. Single source of truth for dev/prod posture."""

    DEV = "dev"
    STAGING = "staging"
    PROD = "prod"


class DatabaseSettings(BaseSettings):
    model_config = SettingsConfigDict(
        env_nested_delimiter="__",
        extra="ignore",
        hide_input_in_errors=True,
        env_file_encoding="utf-8",
    )

    db: DatabaseConfig


class EnvConfig(DatabaseSettings):
    web: WebConfig
    timezone: TimeZoneName = TimeZoneName("Europe/Moscow")

    mail: MailConfig | None = None

    bot: TelegramConfig | None = None
    push: PushConfig

    vk: VkConfig | None = None

    env: Environment = Field(validation_alias="APP_ENV")
    debug: DebugConfig = DebugConfig()

    cosplay2: Cosplay2Config | None = None
    tcloud: TCloudConfig | None = None
    festengine: FestEngineConfig = FestEngineConfig()

    altcha: AltchaConfig | None = None

    scheduler: SchedulerConfig = SchedulerConfig()

    notification: NotificationConfig = NotificationConfig()

    @model_validator(mode="after")
    def _validate_integrations(self) -> EnvConfig:
        enabled = self.web.enabled_oauth_providers
        if SocialProvider.TELEGRAM in enabled and not (
            self.bot and self.bot.oauth_ready
        ):
            msg = "Telegram login requires BOT__CLIENT_ID and BOT__CLIENT_SECRET"
            raise ValueError(msg)
        if SocialProvider.VK in enabled and not (self.vk and self.vk.oauth_ready):
            msg = "VK login requires VK__CLIENT_ID and VK__CLIENT_SECRET"
            raise ValueError(msg)
        if self.scheduler.sync_tcloud_cron and not self.tcloud:
            msg = "Scheduled ticket sync requires TCLOUD__API_KEY"
            raise ValueError(msg)
        if self.scheduler.sync_cosplay2_cron and not self.cosplay2:
            msg = "Scheduled cosplay sync requires COSPLAY2 credentials"
            raise ValueError(msg)
        return self

    @model_validator(mode="after")
    def _apply_environment_posture(self) -> EnvConfig:
        if self.env is Environment.DEV:
            self._apply_dev_defaults()
        elif self.mail is None:
            msg = "Configure MAIL__* outside development to avoid logging login codes"
            raise ValueError(msg)

        if self.env is Environment.PROD:
            if "cookie_secure" not in self.web.model_fields_set:
                self.web.cookie_secure = True
            self._validate_production()
        return self

    def _apply_dev_defaults(self) -> None:
        explicit = self.debug.model_fields_set
        if "enabled" not in explicit:
            self.debug.enabled = True
        if "logging_level" not in explicit:
            self.debug.logging_level = logging.DEBUG
        if "json_logs" not in explicit:
            self.debug.json_logs = False

    def _validate_production(self) -> None:
        if self.debug.enabled:
            msg = "DEBUG__ENABLED must be False when APP_ENV=prod"
            raise ValueError(msg)
        if not self.web.cookie_secure:
            msg = "WEB__COOKIE_SECURE must be True when APP_ENV=prod"
            raise ValueError(msg)
        if self.web.public_url.scheme != "https":
            msg = "WEB__PUBLIC_URL must use HTTPS when APP_ENV=prod"
            raise ValueError(msg)
        if len(self.web.secret_key.get_secret_value().strip()) < MIN_SECRET_LENGTH:
            msg = (
                f"WEB__SECRET_KEY needs at least {MIN_SECRET_LENGTH} characters in prod"
            )
            raise ValueError(msg)
