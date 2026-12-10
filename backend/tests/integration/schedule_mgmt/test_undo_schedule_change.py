from collections.abc import Callable
from uuid import UUID

import pytest
from dishka import AsyncContainer

from fanfan.adapters.db.gateways.mailings import MailingGateway
from fanfan.adapters.db.gateways.outbox import OutboxGateway
from fanfan.adapters.db.gateways.schedule_changes import ScheduleChangeGateway
from fanfan.adapters.db.gateways.schedule_entries import ScheduleEntryGateway
from fanfan.adapters.db.uow import UnitOfWork
from fanfan.application.dto.page import CursorPagination
from fanfan.application.interactors.schedule_mgmt import (
    UndoScheduleChange,
    UndoScheduleChangeInput,
)
from fanfan.core.events.schedule import ScheduleChangeCreated, ScheduleChangeUndone
from fanfan.core.exceptions.base import AccessDenied
from fanfan.core.exceptions.schedule import (
    OutdatedScheduleChange,
    ScheduleChangeNotFound,
)
from fanfan.core.models.mailing import Mailing
from fanfan.core.models.schedule_change import ScheduleChange
from fanfan.core.models.schedule_entry import ScheduleEvent
from fanfan.core.models.user import User
from fanfan.core.vo.schedule_change import (
    ScheduleChangeId,
)
from fanfan.core.vo.schedule_entry import generate_schedule_entry_id
from tests.integration.conftest import as_outbox

pytestmark = [
    pytest.mark.asyncio,
    pytest.mark.integration,
]


def _schedule_event(
    number: int,
    order: float,
    *,
    is_current: bool = False,
    is_skipped: bool = False,
) -> ScheduleEvent:
    return ScheduleEvent(
        id=generate_schedule_entry_id(),
        number=number,
        title=f"Событие {number}",
        duration_seconds=15,
        order=order,
        is_current=is_current,
        is_skipped=is_skipped,
        nomination_title=None,
    )


async def test_undo_skipped_change_unskips_event(
    dishka_request: AsyncContainer,
    schedule_editor: User,
    login: Callable[[User], None],
    outbox: OutboxGateway,
    uow: UnitOfWork,
) -> None:
    interactor = await dishka_request.get(UndoScheduleChange)
    schedule_gateway = await dishka_request.get(ScheduleEntryGateway)
    changes_gateway = await dishka_request.get(ScheduleChangeGateway)
    mailing_gateway = await dishka_request.get(MailingGateway)
    login(schedule_editor)

    event = _schedule_event(1, 1, is_skipped=True)
    await schedule_gateway.add(event)
    mailing = Mailing.create(by_user_id=schedule_editor.id)
    await mailing_gateway.add(mailing)
    change = ScheduleChange.skipped(
        event_id=event.id,
        mailing_id=mailing.id,
        user_id=schedule_editor.id,
        next_event_changed=False,
    )
    await changes_gateway.add(change)
    await uow.commit()

    await interactor(UndoScheduleChangeInput(schedule_change_id=change.id))

    saved_event = await schedule_gateway.get_event(event.id)
    assert saved_event is not None
    assert saved_event.is_skipped is False

    assert await changes_gateway.get_by_id(change.id) is None
    assert (
        await changes_gateway.read_list_schedule_changes(
            pagination=CursorPagination(limit=100)
        )
        == []
    )

    assert [
        (m.subject, m.payload) for m in await outbox.fetch_unpublished(1000)
    ] == as_outbox(
        ScheduleChangeCreated(schedule_change_id=change.id),
        ScheduleChangeUndone(mailing_id=mailing.id),
    )


async def test_undo_unskipped_change_skips_event(
    dishka_request: AsyncContainer,
    schedule_editor: User,
    login: Callable[[User], None],
    outbox: OutboxGateway,
    uow: UnitOfWork,
) -> None:
    interactor = await dishka_request.get(UndoScheduleChange)
    schedule_gateway = await dishka_request.get(ScheduleEntryGateway)
    changes_gateway = await dishka_request.get(ScheduleChangeGateway)
    mailing_gateway = await dishka_request.get(MailingGateway)
    login(schedule_editor)

    event = _schedule_event(1, 1, is_skipped=False)
    await schedule_gateway.add(event)
    mailing = Mailing.create(by_user_id=schedule_editor.id)
    await mailing_gateway.add(mailing)
    change = ScheduleChange.unskipped(
        event_id=event.id,
        mailing_id=mailing.id,
        user_id=schedule_editor.id,
        next_event_changed=False,
    )
    await changes_gateway.add(change)
    await uow.commit()

    await interactor(UndoScheduleChangeInput(schedule_change_id=change.id))

    saved_event = await schedule_gateway.get_event(event.id)
    assert saved_event is not None
    assert saved_event.is_skipped is True
    assert await changes_gateway.get_by_id(change.id) is None

    assert [
        (m.subject, m.payload) for m in await outbox.fetch_unpublished(1000)
    ] == as_outbox(
        ScheduleChangeCreated(schedule_change_id=change.id),
        ScheduleChangeUndone(mailing_id=mailing.id),
    )


async def test_undo_moved_change_places_event_back_on_top(
    dishka_request: AsyncContainer,
    schedule_editor: User,
    login: Callable[[User], None],
    outbox: OutboxGateway,
    uow: UnitOfWork,
) -> None:
    interactor = await dishka_request.get(UndoScheduleChange)
    schedule_gateway = await dishka_request.get(ScheduleEntryGateway)
    changes_gateway = await dishka_request.get(ScheduleChangeGateway)
    mailing_gateway = await dishka_request.get(MailingGateway)
    login(schedule_editor)

    first = _schedule_event(1, 1)
    moved = _schedule_event(2, 2)
    third = _schedule_event(3, 3)
    for event in (first, moved, third):
        await schedule_gateway.add(event)
    mailing = Mailing.create(by_user_id=schedule_editor.id)
    await mailing_gateway.add(mailing)
    change = ScheduleChange.moved(
        event_id=moved.id,
        previous_entry_id=None,
        mailing_id=mailing.id,
        user_id=schedule_editor.id,
        next_event_changed=False,
    )
    await changes_gateway.add(change)
    await uow.commit()

    await interactor(UndoScheduleChangeInput(schedule_change_id=change.id))

    saved_moved = await schedule_gateway.get_event(moved.id)
    assert saved_moved is not None
    assert saved_moved.order == 0
    assert await changes_gateway.get_by_id(change.id) is None

    assert [
        (m.subject, m.payload) for m in await outbox.fetch_unpublished(1000)
    ] == as_outbox(
        ScheduleChangeCreated(schedule_change_id=change.id),
        ScheduleChangeUndone(mailing_id=mailing.id),
    )


async def test_undo_set_as_current_restores_previous_event(
    dishka_request: AsyncContainer,
    schedule_editor: User,
    login: Callable[[User], None],
    outbox: OutboxGateway,
    uow: UnitOfWork,
) -> None:
    interactor = await dishka_request.get(UndoScheduleChange)
    schedule_gateway = await dishka_request.get(ScheduleEntryGateway)
    changes_gateway = await dishka_request.get(ScheduleChangeGateway)
    mailing_gateway = await dishka_request.get(MailingGateway)
    login(schedule_editor)

    previous = _schedule_event(1, 1)
    changed = _schedule_event(2, 2, is_current=True)
    await schedule_gateway.add(previous)
    await schedule_gateway.add(changed)
    mailing = Mailing.create(by_user_id=schedule_editor.id)
    await mailing_gateway.add(mailing)
    change = ScheduleChange.set_as_current(
        changed_event_id=changed.id,
        previous_event_id=previous.id,
        mailing_id=mailing.id,
        user_id=schedule_editor.id,
    )
    await changes_gateway.add(change)
    await uow.commit()

    await interactor(UndoScheduleChangeInput(schedule_change_id=change.id))

    saved_changed = await schedule_gateway.get_event(changed.id)
    saved_previous = await schedule_gateway.get_event(previous.id)
    assert saved_changed is not None
    assert saved_previous is not None
    assert saved_changed.is_current is False
    assert saved_previous.is_current is True
    assert await changes_gateway.get_by_id(change.id) is None

    assert [
        (m.subject, m.payload) for m in await outbox.fetch_unpublished(1000)
    ] == as_outbox(
        ScheduleChangeCreated(schedule_change_id=change.id),
        ScheduleChangeUndone(mailing_id=mailing.id),
    )


async def test_undo_set_as_current_raises_when_current_moved_on(
    dishka_request: AsyncContainer,
    schedule_editor: User,
    login: Callable[[User], None],
    outbox: OutboxGateway,
    uow: UnitOfWork,
) -> None:
    interactor = await dishka_request.get(UndoScheduleChange)
    schedule_gateway = await dishka_request.get(ScheduleEntryGateway)
    changes_gateway = await dishka_request.get(ScheduleChangeGateway)
    login(schedule_editor)

    changed = _schedule_event(1, 1, is_current=False)
    now_current = _schedule_event(2, 2, is_current=True)
    await schedule_gateway.add(changed)
    await schedule_gateway.add(now_current)
    change = ScheduleChange.set_as_current(
        changed_event_id=changed.id,
        previous_event_id=None,
        mailing_id=None,
        user_id=schedule_editor.id,
    )
    await changes_gateway.add(change)
    await uow.commit()

    with pytest.raises(OutdatedScheduleChange):
        await interactor(UndoScheduleChangeInput(schedule_change_id=change.id))
    await uow.rollback()

    saved_now_current = await schedule_gateway.get_event(now_current.id)
    assert saved_now_current is not None
    assert saved_now_current.is_current is True
    assert await changes_gateway.get_by_id(change.id) is not None

    assert [
        (m.subject, m.payload) for m in await outbox.fetch_unpublished(1000)
    ] == as_outbox(ScheduleChangeCreated(schedule_change_id=change.id))


async def test_undo_raises_when_change_not_found(
    dishka_request: AsyncContainer,
    schedule_editor: User,
    login: Callable[[User], None],
    outbox: OutboxGateway,
) -> None:
    interactor = await dishka_request.get(UndoScheduleChange)
    login(schedule_editor)

    unknown_change_id = ScheduleChangeId(UUID("00000000-0000-0000-0000-000000000000"))
    with pytest.raises(ScheduleChangeNotFound):
        await interactor(UndoScheduleChangeInput(schedule_change_id=unknown_change_id))

    assert [(m.subject, m.payload) for m in await outbox.fetch_unpublished(1000)] == []


async def test_undo_without_permission_raises_access_denied(
    dishka_request: AsyncContainer,
    visitor: User,
    login: Callable[[User], None],
    outbox: OutboxGateway,
    uow: UnitOfWork,
) -> None:
    interactor = await dishka_request.get(UndoScheduleChange)
    schedule_gateway = await dishka_request.get(ScheduleEntryGateway)
    changes_gateway = await dishka_request.get(ScheduleChangeGateway)
    login(visitor)

    event = _schedule_event(1, 1, is_skipped=True)
    await schedule_gateway.add(event)
    change = ScheduleChange.skipped(
        event_id=event.id,
        mailing_id=None,
        user_id=None,
        next_event_changed=False,
    )
    await changes_gateway.add(change)
    await uow.commit()

    with pytest.raises(AccessDenied):
        await interactor(UndoScheduleChangeInput(schedule_change_id=change.id))

    saved_event = await schedule_gateway.get_event(event.id)
    assert saved_event is not None
    assert saved_event.is_skipped is True
    assert await changes_gateway.get_by_id(change.id) is not None

    assert [
        (m.subject, m.payload) for m in await outbox.fetch_unpublished(1000)
    ] == as_outbox(ScheduleChangeCreated(schedule_change_id=change.id))
