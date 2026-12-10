from dishka import Provider, Scope, provide, provide_all

from fanfan.adapters.config.models import EnvConfig
from fanfan.application.interactors import ALL_INTERACTORS
from fanfan.application.interactors.notifications.delivery import NotificationConfig
from fanfan.application.interactors.outbox import OutboxConfig
from fanfan.presentation.web.festengine.config import FestEngineConfig


class InteractorsProvider(Provider):
    scope = Scope.REQUEST

    @provide(scope=Scope.APP)
    def get_outbox_config(self, config: EnvConfig) -> OutboxConfig:
        return config.outbox

    @provide(scope=Scope.APP)
    def get_festengine_config(self, config: EnvConfig) -> FestEngineConfig:
        return config.festengine

    @provide(scope=Scope.APP)
    def get_notification_config(self, config: EnvConfig) -> NotificationConfig:
        return config.notification

    interactors = provide_all(*ALL_INTERACTORS)
