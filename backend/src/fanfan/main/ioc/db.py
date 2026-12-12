from collections.abc import AsyncIterable

from dishka import Provider, Scope, provide, provide_all
from sqlalchemy.ext.asyncio import (
    AsyncEngine,
    AsyncSession,
    async_sessionmaker,
)

from fanfan.adapters.db.config import DatabaseConfig
from fanfan.adapters.db.factory import create_engine, create_session_pool
from fanfan.adapters.db.gateways.app_settings import AppSettingsGateway
from fanfan.adapters.db.gateways.deliveries import DeliveryGateway
from fanfan.adapters.db.gateways.feedback import FeedbackGateway
from fanfan.adapters.db.gateways.mailings import MailingGateway
from fanfan.adapters.db.gateways.nominations import NominationGateway
from fanfan.adapters.db.gateways.notifications import NotificationGateway
from fanfan.adapters.db.gateways.participants import ParticipantGateway
from fanfan.adapters.db.gateways.permissions import (
    UserPermissionGateway,
)
from fanfan.adapters.db.gateways.push_subscriptions import (
    PushSubscriptionGateway,
)
from fanfan.adapters.db.gateways.quest_awards import QuestAwardGateway
from fanfan.adapters.db.gateways.schedule_changes import ScheduleChangeGateway
from fanfan.adapters.db.gateways.schedule_entries import ScheduleEntryGateway
from fanfan.adapters.db.gateways.social_identity import SocialIdentityGateway
from fanfan.adapters.db.gateways.subscriptions import SubscriptionGateway
from fanfan.adapters.db.gateways.sync_runs import SyncRunGateway
from fanfan.adapters.db.gateways.tickets import TicketGateway
from fanfan.adapters.db.gateways.user_flags import UserFlagGateway
from fanfan.adapters.db.gateways.users import UserGateway
from fanfan.adapters.db.gateways.votes import VoteGateway
from fanfan.adapters.db.uow import UnitOfWork
from fanfan.adapters.db.worker_lock import WorkerLock


class DbProvider(Provider):
    @provide(scope=Scope.APP)
    async def get_engine(self, config: DatabaseConfig) -> AsyncIterable[AsyncEngine]:
        engine = create_engine(config)
        yield engine
        await engine.dispose()

    @provide(scope=Scope.APP)
    def get_pool(self, engine: AsyncEngine) -> async_sessionmaker[AsyncSession]:
        return create_session_pool(engine)

    @provide(scope=Scope.REQUEST)
    async def get_session(
        self,
        pool: async_sessionmaker[AsyncSession],
    ) -> AsyncIterable[AsyncSession]:
        async with pool() as session:
            yield session

    uow = provide(UnitOfWork, scope=Scope.REQUEST)

    @provide(scope=Scope.REQUEST)
    async def get_worker_lock(self, engine: AsyncEngine) -> AsyncIterable[WorkerLock]:
        lock = WorkerLock(engine)
        yield lock
        await lock.release()


class GatewaysProvider(Provider):
    scope = Scope.REQUEST

    gateways = provide_all(
        AppSettingsGateway,
        FeedbackGateway,
        MailingGateway,
        NominationGateway,
        NotificationGateway,
        DeliveryGateway,
        ParticipantGateway,
        PushSubscriptionGateway,
        QuestAwardGateway,
        ScheduleChangeGateway,
        ScheduleEntryGateway,
        SocialIdentityGateway,
        SubscriptionGateway,
        SyncRunGateway,
        TicketGateway,
        UserFlagGateway,
        UserGateway,
        UserPermissionGateway,
        VoteGateway,
    )
