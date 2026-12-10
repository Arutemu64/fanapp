from dishka import Provider, Scope, provide

from fanfan.adapters.config.models import EnvConfig
from fanfan.application.dto.sync import AvailableSyncSources
from fanfan.core.vo.sync import SyncSource


class SyncProvider(Provider):
    @provide(scope=Scope.APP)
    def get_available_sync_sources(self, config: EnvConfig) -> AvailableSyncSources:
        """Which vendors this deployment is configured for.

        Read here, in the composition root, because the vendor config models live
        in adapters/ and the application layer may not import them.
        """
        available = set()
        if config.cosplay2 is not None:
            available.add(SyncSource.COSPLAY2)
        if config.tcloud is not None:
            available.add(SyncSource.TCLOUD)
        return AvailableSyncSources(frozenset(available))
