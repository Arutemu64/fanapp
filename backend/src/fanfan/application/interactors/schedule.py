import hashlib
import logging
from dataclasses import dataclass
from typing import Annotated

from pydantic import MISSING, BaseModel, Field

from fanfan.adapters.db.gateways.app_settings import AppSettingsGateway
from fanfan.adapters.db.gateways.schedule_entries import ScheduleEntryGateway
from fanfan.adapters.db.uow import UnitOfWork
from fanfan.application.dto.input import InputModel
from fanfan.application.dto.realtime import SSEEventName, SSEMessage
from fanfan.application.ports.realtime_gateway import RealtimeGateway
from fanfan.application.services.current_user import CurrentUserProvider
from fanfan.application.services.permissions import PermissionService
from fanfan.application.services.schedule_edit import ScheduleEditService
from fanfan.core.models.schedule_entry import (
    ScheduleBlockStart,
    ScheduleEntry,
    ScheduleEvent,
)
from fanfan.core.vo.permission import Permission
from fanfan.core.vo.schedule_entry import generate_schedule_entry_id

logger = logging.getLogger(__name__)


@dataclass(frozen=True, slots=True)
class RenderedSchedule:
    """The serialized schedule plus a strong ETag hashed from it (ADR-0047)."""

    etag: str
    payload: str


def _compute_etag(payload: str) -> str:
    digest = hashlib.sha256(payload.encode("utf-8")).hexdigest()
    return f'"{digest}"'


class GetSchedule:
    def __init__(self, schedule_gateway: ScheduleEntryGateway) -> None:
        self.schedule_gateway = schedule_gateway

    async def __call__(self) -> RenderedSchedule:
        schedule = await self.schedule_gateway.read_schedule()
        payload = schedule.model_dump_json()
        return RenderedSchedule(etag=_compute_etag(payload), payload=payload)


class PublishScheduleUpdated:
    """Send ``schedule_updated`` to every screen as a live update."""

    def __init__(self, realtime: RealtimeGateway) -> None:
        self.realtime = realtime

    async def __call__(self) -> None:
        await self.realtime.publish(SSEMessage(SSEEventName.SCHEDULE_UPDATED))


ORDER_INIT = 100.0
ORDER_STEP = 100.0


class ScheduleEventRow(BaseModel):
    number: int | None
    title: str
    duration_seconds: int
    nomination_title: str | None


class ScheduleBlockRow(BaseModel):
    title: str


type ScheduleRow = ScheduleEventRow | ScheduleBlockRow


def build_schedule_entry(row: ScheduleRow, order: float) -> ScheduleEntry:
    """A fresh entry for a row; the import and the demo seed share it."""
    if isinstance(row, ScheduleBlockRow):
        return ScheduleBlockStart(
            id=generate_schedule_entry_id(), title=row.title, order=order
        )
    return ScheduleEvent(
        id=generate_schedule_entry_id(),
        number=row.number,
        title=row.title,
        duration_seconds=row.duration_seconds,
        nomination_title=row.nomination_title,
        order=order,
        is_current=False,
        is_skipped=False,
    )


class ImportScheduleInput(BaseModel):
    schedule: list[ScheduleRow]


class ImportSchedule:
    def __init__(
        self,
        current_user_provider: CurrentUserProvider,
        schedule_gateway: ScheduleEntryGateway,
        schedule_edit: ScheduleEditService,
        publish_schedule_updated: PublishScheduleUpdated,
    ) -> None:
        self.current_user_provider = current_user_provider
        self.schedule_gateway = schedule_gateway
        self.schedule_edit = schedule_edit
        self.publish_schedule_updated = publish_schedule_updated

    @staticmethod
    def _match_existing_entry(
        row: ScheduleRow, candidates: list[ScheduleEntry]
    ) -> ScheduleEntry | None:
        """Find the entry this row updates, or None to create a new one.

        Number is the only identity an event row carries, so a numberless row (a
        break) matches nothing and is imported as a fresh event — the numberless
        events already in the schedule are left to be deleted as orphans.
        Titles are not a fallback for events: several breaks share one title,
        so matching on it would shuffle rows between each other.

        A block row has no number, so it matches a block start by title. That
        keeps the block's id, and with it the schedule changes that recorded a
        move to the block's start, across a re-import.
        """
        if isinstance(row, ScheduleBlockRow):
            return next(
                (
                    e
                    for e in candidates
                    if isinstance(e, ScheduleBlockStart) and e.title == row.title
                ),
                None,
            )

        if row.number is None:
            return None

        return next(
            (
                e
                for e in candidates
                if isinstance(e, ScheduleEvent) and e.number == row.number
            ),
            None,
        )

    async def __call__(self, data: ImportScheduleInput) -> None:
        current_user = await self.current_user_provider.require_user()

        async def mutate() -> None:
            orphaned_entries = await self.schedule_gateway.list_all()
            order = ORDER_INIT
            for row in data.schedule:
                existing_entry = self._match_existing_entry(row, orphaned_entries)
                if existing_entry is None:
                    new_entry = build_schedule_entry(row, order)
                    await self.schedule_gateway.add(new_entry)
                    logger.info(
                        "Schedule entry added during import",
                        extra={
                            "entry_id": str(new_entry.id),
                            "actor_id": str(current_user.id),
                        },
                    )
                else:
                    if isinstance(existing_entry, ScheduleBlockStart):
                        existing_entry.order = order
                    elif isinstance(row, ScheduleEventRow):
                        existing_entry.update_details(
                            title=row.title,
                            duration_seconds=row.duration_seconds,
                            nomination_title=row.nomination_title,
                            order=order,
                        )
                    await self.schedule_gateway.save(existing_entry)
                    orphaned_entries.remove(existing_entry)
                    logger.info(
                        "Schedule entry updated during import",
                        extra={
                            "entry_id": str(existing_entry.id),
                            "actor_id": str(current_user.id),
                        },
                    )
                order += ORDER_STEP
            for e in orphaned_entries:
                await self.schedule_gateway.delete(e)
                logger.info(
                    "Orphaned schedule entry deleted during import",
                    extra={
                        "entry_id": str(e.id),
                        "actor_id": str(current_user.id),
                    },
                )

        await self.schedule_edit.edit(current_user, Permission.SCHEDULE_SETUP, mutate)

        await self.publish_schedule_updated()


class ScheduleSettingsDTO(BaseModel):
    announcement_cooldown_seconds: int = Field(ge=1)
    changeover_seconds: int = Field(ge=0, le=600)


class UpdateScheduleSettingsInput(InputModel):
    announcement_cooldown_seconds: Annotated[int, Field(ge=1)] | MISSING = MISSING
    changeover_seconds: Annotated[int, Field(ge=0, le=600)] | MISSING = MISSING


class GetScheduleSettings:
    def __init__(
        self,
        app_settings_gateway: AppSettingsGateway,
        current_user_provider: CurrentUserProvider,
        perm_service: PermissionService,
    ) -> None:
        self.app_settings_gateway = app_settings_gateway
        self.current_user_provider = current_user_provider
        self.perm_service = perm_service

    async def __call__(self) -> ScheduleSettingsDTO:
        current_user = await self.current_user_provider.require_user()
        await self.perm_service.ensure(
            user=current_user, permission=Permission.SCHEDULE_SETUP
        )

        settings = await self.app_settings_gateway.get()
        return ScheduleSettingsDTO(
            announcement_cooldown_seconds=settings.limits.announcement_cooldown_seconds,
            changeover_seconds=settings.schedule.changeover_seconds,
        )


class UpdateScheduleSettings:
    def __init__(
        self,
        app_settings_gateway: AppSettingsGateway,
        current_user_provider: CurrentUserProvider,
        perm_service: PermissionService,
        uow: UnitOfWork,
        realtime: RealtimeGateway,
    ) -> None:
        self.app_settings_gateway = app_settings_gateway
        self.current_user_provider = current_user_provider
        self.perm_service = perm_service
        self.uow = uow
        self.realtime = realtime

    async def __call__(self, data: UpdateScheduleSettingsInput) -> None:
        current_user = await self.current_user_provider.require_user()
        await self.perm_service.ensure(
            user=current_user, permission=Permission.SCHEDULE_SETUP
        )

        changes = data.model_dump()
        changeover_seconds = changes.get("changeover_seconds")
        settings = await self.app_settings_gateway.get_for_update()
        changeover_changed = (
            changeover_seconds is not None
            and changeover_seconds != settings.schedule.changeover_seconds
        )
        settings.update_limits(
            announcement_cooldown_seconds=changes.get("announcement_cooldown_seconds")
        )
        settings.update_schedule(changeover_seconds=changeover_seconds)
        await self.app_settings_gateway.save(settings)
        await self.uow.commit()
        logger.info(
            "Schedule settings updated",
            extra={"actor_id": str(current_user.id)},
        )

        if changeover_changed:
            await self.realtime.publish(SSEMessage(SSEEventName.CONFIG_UPDATED))
