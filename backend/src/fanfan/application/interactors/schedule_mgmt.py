import enum
import logging
from collections.abc import Awaitable, Callable
from typing import Self

from pydantic import BaseModel, model_validator

from fanfan.adapters.db.gateways.schedule_changes import ScheduleChangeGateway
from fanfan.adapters.db.gateways.schedule_entries import ScheduleEntryGateway
from fanfan.adapters.db.gateways.users import UserGateway
from fanfan.application.dto.page import CursorPagination, cut_page
from fanfan.application.dto.schedule_change import ScheduleChangeFullDTO
from fanfan.application.services.current_user import CurrentUserProvider
from fanfan.application.services.permissions import PermissionService
from fanfan.application.services.schedule_edit import ScheduleEditService
from fanfan.application.services.schedule_operations import ScheduleOperations
from fanfan.core.exceptions.schedule import (
    EventNotFound,
    OutdatedScheduleChange,
    ScheduleChangeNotFound,
)
from fanfan.core.exceptions.users import UserNotFound
from fanfan.core.models.schedule_entry import ScheduleEntry, ScheduleEvent
from fanfan.core.models.user import User
from fanfan.core.vo.permission import Permission
from fanfan.core.vo.schedule_change import ScheduleChangeId, ScheduleChangeType
from fanfan.core.vo.schedule_entry import ScheduleEntryId
from fanfan.core.vo.user import STAGE_CONSOLE_USER_ID

logger = logging.getLogger(__name__)


class SetCurrentScheduleEventInput(BaseModel):
    event_id: ScheduleEntryId | None


class SetCurrentScheduleEvent:
    def __init__(
        self,
        current_user_provider: CurrentUserProvider,
        schedule_operations: ScheduleOperations,
    ) -> None:
        self.current_user_provider = current_user_provider
        self.schedule_operations = schedule_operations

    async def __call__(self, data: SetCurrentScheduleEventInput) -> None:
        user = await self.current_user_provider.require_user()
        await self.schedule_operations.set_current(user, data.event_id)


class MoveScheduleEventInput(BaseModel):
    event_id: ScheduleEntryId
    # None moves the event to the top of the schedule.
    place_after_entry_id: ScheduleEntryId | None


class MoveScheduleEvent:
    def __init__(
        self,
        current_user_provider: CurrentUserProvider,
        schedule_operations: ScheduleOperations,
    ) -> None:
        self.current_user_provider = current_user_provider
        self.schedule_operations = schedule_operations

    async def __call__(self, data: MoveScheduleEventInput) -> None:
        user = await self.current_user_provider.require_user()
        await self.schedule_operations.move(
            user, data.event_id, data.place_after_entry_id
        )


class UpdateScheduleEventSkipInput(BaseModel):
    event_id: ScheduleEntryId
    is_skipped: bool


class UpdateScheduleEventSkip:
    def __init__(
        self,
        current_user_provider: CurrentUserProvider,
        schedule_operations: ScheduleOperations,
    ) -> None:
        self.current_user_provider = current_user_provider
        self.schedule_operations = schedule_operations

    async def __call__(self, data: UpdateScheduleEventSkipInput) -> None:
        user = await self.current_user_provider.require_user()
        await self.schedule_operations.set_skipped(
            user, data.event_id, is_skipped=data.is_skipped
        )


class UndoScheduleChangeInput(BaseModel):
    schedule_change_id: ScheduleChangeId


class UndoScheduleChange:
    def __init__(
        self,
        current_user_provider: CurrentUserProvider,
        changes_gateway: ScheduleChangeGateway,
        schedule_gateway: ScheduleEntryGateway,
        schedule_edit: ScheduleEditService,
    ) -> None:
        self.current_user_provider = current_user_provider
        self.changes_gateway = changes_gateway
        self.schedule_gateway = schedule_gateway
        self.schedule_edit = schedule_edit

    async def _handle_set_as_current(
        self,
        changed_event: ScheduleEvent | None,
        previous_event: ScheduleEvent | None,
    ) -> None:
        current_event = await self.schedule_gateway.get_current()

        if changed_event != current_event:
            raise OutdatedScheduleChange

        if changed_event:
            changed_event.unset_current()
            await self.schedule_gateway.save(changed_event)

        if previous_event:
            previous_event.set_current()
            await self.schedule_gateway.save(previous_event)

    async def _handle_moved(
        self,
        changed_event: ScheduleEvent,
        place_after_event: ScheduleEntry | None,
    ) -> None:
        if place_after_event:
            place_before_event = await self.schedule_gateway.get_next_by_order(
                place_after_event.order
            )
            if place_before_event:
                changed_event.place_after(place_after_event, place_before_event)
            else:
                changed_event.place_after(place_after_event, None)
        else:
            first_entry = await self.schedule_gateway.get_first()
            changed_event.place_before_first(first_entry)

        await self.schedule_gateway.save(changed_event)

    @staticmethod
    async def _require[T](
        load: Callable[[ScheduleEntryId], Awaitable[T | None]],
        entry_id: ScheduleEntryId | None,
    ) -> T | None:
        if entry_id is None:
            return None
        entry = await load(entry_id)
        if entry is None:
            raise EventNotFound
        return entry

    async def __call__(self, data: UndoScheduleChangeInput) -> None:
        user = await self.current_user_provider.require_user()

        async def mutate() -> None:
            schedule_change = await self.changes_gateway.get_by_id(
                data.schedule_change_id
            )
            if schedule_change is None:
                raise ScheduleChangeNotFound

            changed_event = await self._require(
                self.schedule_gateway.get_event, schedule_change.changed_event_id
            )

            if schedule_change.type is ScheduleChangeType.SET_AS_CURRENT:
                previous_event = await self._require(
                    self.schedule_gateway.get_event, schedule_change.related_entry_id
                )
                await self._handle_set_as_current(changed_event, previous_event)

            if schedule_change.type is ScheduleChangeType.MOVED and changed_event:
                place_after_entry = await self._require(
                    self.schedule_gateway.get_entry, schedule_change.related_entry_id
                )
                await self._handle_moved(changed_event, place_after_entry)

            if schedule_change.type is ScheduleChangeType.SKIPPED and changed_event:
                changed_event.unskip()
                await self.schedule_gateway.save(changed_event)

            if schedule_change.type is ScheduleChangeType.UNSKIPPED and changed_event:
                changed_event.skip()
                await self.schedule_gateway.save(changed_event)

            await self.schedule_edit.cancel_mailing(schedule_change.mailing_id)
            schedule_change.mark_undone()
            await self.changes_gateway.delete(schedule_change)

        await self.schedule_edit.edit(user, Permission.SCHEDULE_MANAGE, mutate)

        logger.info(
            "Schedule change reverted",
            extra={
                "schedule_change_id": str(data.schedule_change_id),
                "actor_id": str(user.id),
            },
        )


class ListScheduleChangesInput(BaseModel):
    pagination: CursorPagination


class ListScheduleChangesOutput(BaseModel):
    schedule_changes: list[ScheduleChangeFullDTO]
    next_cursor: str | None


class ListScheduleChanges:
    def __init__(
        self,
        schedule_change_gateway: ScheduleChangeGateway,
        current_user_provider: CurrentUserProvider,
        perm_service: PermissionService,
    ) -> None:
        self.schedule_change_gateway = schedule_change_gateway
        self.current_user_provider = current_user_provider
        self.perm_service = perm_service

    async def __call__(
        self, data: ListScheduleChangesInput
    ) -> ListScheduleChangesOutput:
        current_user = await self.current_user_provider.require_user()
        await self.perm_service.ensure(
            user=current_user, permission=Permission.SCHEDULE_MANAGE
        )
        rows = await self.schedule_change_gateway.read_list_schedule_changes(
            pagination=data.pagination
        )
        schedule_changes, next_cursor = cut_page(rows, data.pagination)
        return ListScheduleChangesOutput(
            schedule_changes=schedule_changes, next_cursor=next_cursor
        )


class StageConsoleAction(enum.StrEnum):
    SET_CURRENT = "set_current"
    SKIP = "skip"
    UNSKIP = "unskip"
    MOVE = "move"
    UNMOVE = "unmove"


class ApplyStageConsoleActionInput(BaseModel):
    action: StageConsoleAction
    number: int
    # MOVE: the event to place it after. UNMOVE: where the cancelled move put it.
    after_number: int | None = None

    @model_validator(mode="after")
    def _placing_needs_after_number(self) -> Self:
        placing = self.action in {StageConsoleAction.MOVE, StageConsoleAction.UNMOVE}
        if placing and self.after_number is None:
            msg = f"{self.action} needs after_number"
            raise ValueError(msg)
        return self


class ApplyStageConsoleAction:
    """Apply what the stage console (FestEngine) did, as its service user.

    Events are addressed by number, the only key both sides share. The edits
    run through ``ScheduleOperations``, like an organizer's (docs/adr/0048).
    """

    def __init__(
        self,
        user_gateway: UserGateway,
        perm_service: PermissionService,
        schedule_gateway: ScheduleEntryGateway,
        changes_gateway: ScheduleChangeGateway,
        schedule_operations: ScheduleOperations,
    ) -> None:
        self.user_gateway = user_gateway
        self.perm_service = perm_service
        self.schedule_gateway = schedule_gateway
        self.changes_gateway = changes_gateway
        self.schedule_operations = schedule_operations

    async def __call__(self, data: ApplyStageConsoleActionInput) -> bool:
        """Return whether the schedule changed."""
        actor = await self.user_gateway.get_by_id(STAGE_CONSOLE_USER_ID)
        if actor is None:
            raise UserNotFound
        # The operations check this too, but an ignored unmove never reaches
        # them and must not answer an unauthorized caller either.
        await self.perm_service.ensure(
            user=actor, permission=Permission.SCHEDULE_MANAGE
        )
        # Re-entrant: the operations take it again within this transaction.
        await self.schedule_gateway.lock_for_edit()
        event = await self._require_event(data.number)

        match data.action:
            case StageConsoleAction.SET_CURRENT:
                return await self.schedule_operations.set_current(actor, event.id)
            case StageConsoleAction.SKIP | StageConsoleAction.UNSKIP:
                return await self.schedule_operations.set_skipped(
                    actor,
                    event.id,
                    is_skipped=data.action is StageConsoleAction.SKIP,
                )
            case StageConsoleAction.MOVE:
                after_event = await self._require_event(data.after_number)
                return await self.schedule_operations.move(
                    actor, event.id, after_event.id
                )
            case StageConsoleAction.UNMOVE:
                return await self._unmove(actor, event, data.after_number)

    async def _require_event(self, number: int | None) -> ScheduleEvent:
        if number is None:
            raise EventNotFound
        event = await self.schedule_gateway.get_event_by_number(number)
        if event is None:
            raise EventNotFound
        return event

    async def _unmove(
        self, actor: User, event: ScheduleEvent, after_number: int | None
    ) -> bool:
        """Move the event back, but only while it still sits where the console put it.

        Any other state (an organizer moved it since, or a retry already moved
        it back) is left alone rather than guessed at.
        """
        latest_change = await self.changes_gateway.get_latest_for_event(event.id)
        moved_by_console = (
            latest_change is not None
            and latest_change.type is ScheduleChangeType.MOVED
            and latest_change.user_id == STAGE_CONSOLE_USER_ID
        )
        previous_entry = await self.schedule_gateway.get_previous_by_order(event.order)
        still_in_place = (
            after_number is not None
            and isinstance(previous_entry, ScheduleEvent)
            and previous_entry.number == after_number
        )
        if latest_change is None or not moved_by_console or not still_in_place:
            logger.warning(
                "Stage console unmove ignored",
                extra={
                    "event_id": str(event.id),
                    "moved_by_console": moved_by_console,
                    "still_in_place": still_in_place,
                },
            )
            return False
        return await self.schedule_operations.move(
            actor, event.id, latest_change.related_entry_id
        )
