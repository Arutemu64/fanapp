from dishka import AsyncContainer, Provider, make_async_container
from dishka.integrations.fastapi import FastapiProvider

from fanfan.adapters.config.models import EnvConfig
from fanfan.main.db_config import DbConfigProvider
from fanfan.main.ioc.auth import OAuthProvider
from fanfan.main.ioc.captcha import CaptchaProvider
from fanfan.main.ioc.config import ConfigProvider
from fanfan.main.ioc.cosplay2 import Cosplay2Provider
from fanfan.main.ioc.db import DbProvider, GatewaysProvider
from fanfan.main.ioc.disabled import DisabledTelegramProvider, DisabledVkProvider
from fanfan.main.ioc.expiring import ExpiringStateProvider
from fanfan.main.ioc.id_provider import SystemAuthProvider, WebAuthProvider
from fanfan.main.ioc.in_process import InProcessProvider
from fanfan.main.ioc.interactors import InteractorsProvider
from fanfan.main.ioc.mail import MailProvider
from fanfan.main.ioc.push import PushProvider
from fanfan.main.ioc.services import ServicesProvider
from fanfan.main.ioc.stream import StreamProvider
from fanfan.main.ioc.sync import SyncProvider
from fanfan.main.ioc.tcloud import TCloudProvider
from fanfan.main.ioc.telegram import TelegramProvider
from fanfan.main.ioc.vk import VkProvider


def get_common_providers(config: EnvConfig) -> list[Provider]:
    return [
        ConfigProvider(),
        CaptchaProvider(),
        DbConfigProvider(),
        DbProvider(),
        InteractorsProvider(),
        InProcessProvider(),
        TelegramProvider(config.bot)
        if config.bot and config.bot.notifications_ready
        else DisabledTelegramProvider(),
        ExpiringStateProvider(),
        TCloudProvider(),
        ServicesProvider(),
        GatewaysProvider(),
        StreamProvider(),
        SyncProvider(),
        Cosplay2Provider(),
        PushProvider(),
        MailProvider(),
        OAuthProvider(),
        VkProvider(config.vk)
        if config.vk and config.vk.notifications_ready
        else DisabledVkProvider(),
    ]


def create_web_container(config: EnvConfig) -> AsyncContainer:
    providers = get_common_providers(config)
    providers += [FastapiProvider(), WebAuthProvider()]
    return make_async_container(*providers, context={EnvConfig: config})


def create_system_container(config: EnvConfig) -> AsyncContainer:
    providers = get_common_providers(config)
    providers += [SystemAuthProvider()]
    return make_async_container(*providers, context={EnvConfig: config})
