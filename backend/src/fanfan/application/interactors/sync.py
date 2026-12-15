import logging

from pydantic import BaseModel

from fanfan.adapters.db.gateways.sync_runs import SyncRunGateway
from fanfan.adapters.db.uow import UnitOfWork
from fanfan.application.commands.sync import RunSyncCommand
from fanfan.application.dto.sync import (
    AvailableSyncSources,
    SyncRunDTO,
    SyncSourceStatusDTO,
)
from fanfan.application.interactors.cosplay import SyncCosplay
from fanfan.application.interactors.tickets import SyncTickets
from fanfan.application.services.current_user import CurrentUserProvider
from fanfan.application.services.permissions import PermissionService
from fanfan.application.services.sync_run_tracker import (
    SYNC_FAILED_ERROR,
    SyncRunTracker,
)
from fanfan.core.exceptions.votes import VoteAlreadyExists
from fanfan.core.models.sync_run import SyncRun
from fanfan.core.vo.permission import Permission
from fanfan.core.vo.sync import SyncRunId, SyncSource

logger = logging.getLogger(__name__)


class ExecuteCosplaySync:
    """Run a Cosplay2 sync and record it, for every trigger.

    Cron, the CLI and the worker all go through here rather than calling
    SyncCosplay directly, so every run leaves an audit row and takes part in the
    one-active-run-per-source guard.
    """

    def __init__(
        self,
        current_user_provider: CurrentUserProvider,
        perm_service: PermissionService,
        tracker: SyncRunTracker,
        sync_cosplay: SyncCosplay,
    ) -> None:
        self.current_user_provider = current_user_provider
        self.perm_service = perm_service
        self.tracker = tracker
        self.sync_cosplay = sync_cosplay

    async def __call__(self, run_id: SyncRunId | None = None) -> None:
        current_user = await self.current_user_provider.require_user()
        await self.perm_service.ensure(
            user=current_user, permission=Permission.SYNC_RUN
        )

        run = await self.tracker.start(SyncSource.COSPLAY2, run_id, current_user.id)
        if run is None:
            return

        try:
            output = await self.sync_cosplay()
        except VoteAlreadyExists:
            await self.tracker.fail(
                run,
                "После переноса участника у одного зрителя было бы два голоса "
                "в одной номинации. Проверь номинации в Cosplay2. Голоса сохранены.",
            )
            return
        except Exception:
            logger.exception("Cosplay2 sync failed", extra={"sync_run_id": str(run.id)})
            await self.tracker.fail(run, SYNC_FAILED_ERROR)
            return

        await self.tracker.finish(
            run,
            f"Номинаций: {output.nominations_count}, "
            f"участников: {output.participants_count}",
        )


class ExecuteTicketsSync:
    """Run a TicketsCloud sync and record it, for every trigger.

    Kept separate from ExecuteCosplaySync rather than dispatching on source in
    one interactor: Dishka resolves constructor dependencies eagerly, and the
    vendor config providers raise when their vendor is unset. A single
    interactor injecting both syncs would fail to resolve on a deployment that
    configures only one of the two — and both are independently optional.
    """

    def __init__(
        self,
        current_user_provider: CurrentUserProvider,
        perm_service: PermissionService,
        tracker: SyncRunTracker,
        sync_tickets: SyncTickets,
    ) -> None:
        self.current_user_provider = current_user_provider
        self.perm_service = perm_service
        self.tracker = tracker
        self.sync_tickets = sync_tickets

    async def __call__(self, run_id: SyncRunId | None = None) -> None:
        current_user = await self.current_user_provider.require_user()
        await self.perm_service.ensure(
            user=current_user, permission=Permission.SYNC_RUN
        )

        run = await self.tracker.start(SyncSource.TCLOUD, run_id, current_user.id)
        if run is None:
            return

        try:
            output = await self.sync_tickets()
        except Exception:
            logger.exception(
                "TicketsCloud sync failed", extra={"sync_run_id": str(run.id)}
            )
            await self.tracker.fail(run, SYNC_FAILED_ERROR)
            return

        await self.tracker.finish(
            run,
            f"Новых билетов: {output.new_tickets_count}, "
            f"возвратов: {output.revoked_tickets_count}",
        )


class GetSyncSources:
    def __init__(
        self,
        current_user_provider: CurrentUserProvider,
        perm_service: PermissionService,
        sync_run_gateway: SyncRunGateway,
        available_sources: AvailableSyncSources,
    ) -> None:
        self.current_user_provider = current_user_provider
        self.perm_service = perm_service
        self.sync_run_gateway = sync_run_gateway
        self.available_sources = available_sources

    async def __call__(self) -> list[SyncSourceStatusDTO]:
        current_user = await self.current_user_provider.require_user()
        await self.perm_service.ensure(
            user=current_user, permission=Permission.SYNC_RUN
        )

        latest = await self.sync_run_gateway.read_latest_by_source()
        return [
            SyncSourceStatusDTO(
                source=source,
                available=source in self.available_sources,
                last_run=latest.get(source),
            )
            for source in SyncSource
        ]


class RequestSyncInput(BaseModel):
    source: SyncSource


class RequestSync:
    """Queue a sync for an organizer and hand back immediately.

    The actual work happens in the worker (see ExecuteCosplaySync /
    ExecuteTicketsSync) — a full TicketsCloud sweep is unbounded and would
    outlive the HTTP request, and the API container is replaced on every deploy.
    """

    def __init__(
        self,
        current_user_provider: CurrentUserProvider,
        perm_service: PermissionService,
        tracker: SyncRunTracker,
        sync_run_gateway: SyncRunGateway,
        uow: UnitOfWork,
    ) -> None:
        self.current_user_provider = current_user_provider
        self.perm_service = perm_service
        self.tracker = tracker
        self.sync_run_gateway = sync_run_gateway
        self.uow = uow

    async def __call__(self, data: RequestSyncInput) -> SyncRunDTO:
        current_user = await self.current_user_provider.require_user()
        await self.perm_service.ensure(
            user=current_user, permission=Permission.SYNC_RUN
        )

        await self.tracker.reap_stale(data.source)

        run = SyncRun.create(source=data.source, by_user_id=current_user.id)
        await self.sync_run_gateway.add(run)
        self.uow.enqueue(RunSyncCommand(sync_run_id=run.id, source=run.source))
        await self.uow.commit()

        logger.info(
            "Sync requested",
            extra={
                "sync_run_id": str(run.id),
                "source": run.source.value,
                "actor_id": str(current_user.id),
            },
        )
        return SyncRunDTO(
            id=run.id,
            source=run.source,
            status=run.status,
            started_at=run.started_at,
            finished_at=run.finished_at,
            result=run.result,
            error=run.error,
        )
