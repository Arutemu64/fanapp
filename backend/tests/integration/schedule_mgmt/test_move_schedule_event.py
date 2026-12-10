from collections.abc import Callable
from datetime import timedelta
from uuid import UUID

import pytest
from dishka import AsyncContainer
from sqlalchemy import update
from sqlalchemy.ext.asyncio import AsyncSession

from fanfan.adapters.db.gateways.mailings import MailingGateway
from fanfan.adapters.db.gateways.outbox import OutboxGateway
from fanfan.adapters.db.gateways.schedule_changes import ScheduleChangeGateway
from fanfan.adapters.db.gateways.schedule_entries import ScheduleEntryGateway
from fanfan.adapters.db.models import ScheduleChangeORM
from fanfan.adapters.db.uow import UnitOfWork
from fanfan.application.dto.page import CursorPagination
from fanfan.application.interactors.schedule_mgmt import (
    MoveScheduleEvent,
    MoveScheduleEventInput,
)
from fanfan.core.events.schedule import ScheduleChangeCreated
from fanfan.core.exceptions.base import AccessDenied
from fanfan.core.exceptions.schedule import (
    EventNotFound,
    SameEventsAreNotAllowed,
    ScheduleEditTooFast,
)
from fanfan.core.models.schedule_entry import ScheduleBlockStart, ScheduleEvent
from fanfan.core.models.user import User
from fanfan.core.vo.schedule_change import ScheduleChangeType
from fanfan.core.vo.schedule_entry import (
    ScheduleEntryId,
    generate_schedule_entry_id,
)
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
) -> ScheduleEvent:
    return ScheduleEvent(
        id=generate_schedule_entry_id(),
        number=number,
        title=f"Событие {number}",
        duration_seconds=15,
        order=order,
        is_current=is_current,
        is_skipped=False,
        nomination_title=None,
    )


async def test_move_reorders_event_and_records_change(
    dishka_request: AsyncContainer,
    schedule_editor: User,
    login: Callable[[User], None],
    outbox: OutboxGateway,
    uow: UnitOfWork,
) -> None:
    interactor = await dishka_request.get(MoveScheduleEvent)
    schedule_gateway = await dishka_request.get(ScheduleEntryGateway)
    changes_gateway = await dishka_request.get(ScheduleChangeGateway)
    mailing_gateway = await dishka_request.get(MailingGateway)
    login(schedule_editor)

    first = _schedule_event(1, 1)
    second = _schedule_event(2, 2)
    third = _schedule_event(3, 3)
    for event in (first, second, third):
        await schedule_gateway.add(event)
    await uow.commit()

    await interactor(
        MoveScheduleEventInput(
            event_id=first.id,
            place_after_entry_id=second.id,
        )
    )

    saved_first = await schedule_gateway.get_event(first.id)
    assert saved_first is not None
    assert saved_first.order == 2.5

    changes = await changes_gateway.read_list_schedule_changes(
        pagination=CursorPagination(limit=100)
    )
    assert len(changes) == 1
    change = changes[0]
    assert change.type == ScheduleChangeType.MOVED
    assert change.changed_event is not None
    assert change.changed_event.id == first.id
    assert change.related_entry is None
    assert change.next_event_changed is False
    assert change.user is not None
    assert change.user.id == schedule_editor.id
    assert change.mailing_id is not None

    mailing = await mailing_gateway.get(change.mailing_id)
    assert mailing is not None
    assert mailing.by_user_id == schedule_editor.id

    assert [
        (m.subject, m.payload) for m in await outbox.fetch_unpublished(1000)
    ] == as_outbox(ScheduleChangeCreated(schedule_change_id=change.id))


async def test_move_records_previous_event_and_next_change(
    dishka_request: AsyncContainer,
    schedule_editor: User,
    login: Callable[[User], None],
    outbox: OutboxGateway,
    uow: UnitOfWork,
) -> None:
    interactor = await dishka_request.get(MoveScheduleEvent)
    schedule_gateway = await dishka_request.get(ScheduleEntryGateway)
    changes_gateway = await dishka_request.get(ScheduleChangeGateway)
    login(schedule_editor)

    current = _schedule_event(1, 1, is_current=True)
    second = _schedule_event(2, 2)
    third = _schedule_event(3, 3)
    for event in (current, second, third):
        await schedule_gateway.add(event)
    await uow.commit()

    await interactor(
        MoveScheduleEventInput(
            event_id=second.id,
            place_after_entry_id=third.id,
        )
    )

    saved_second = await schedule_gateway.get_event(second.id)
    assert saved_second is not None
    assert saved_second.order == 4

    changes = await changes_gateway.read_list_schedule_changes(
        pagination=CursorPagination(limit=100)
    )
    assert len(changes) == 1
    change = changes[0]
    assert change.type == ScheduleChangeType.MOVED
    assert change.changed_event is not None
    assert change.changed_event.id == second.id
    assert change.related_entry is not None
    assert change.related_entry.id == current.id
    assert change.next_event_changed is True

    assert [
        (m.subject, m.payload) for m in await outbox.fetch_unpublished(1000)
    ] == as_outbox(ScheduleChangeCreated(schedule_change_id=change.id))


async def test_move_event_after_itself_raises(
    dishka_request: AsyncContainer,
    schedule_editor: User,
    login: Callable[[User], None],
    outbox: OutboxGateway,
    uow: UnitOfWork,
) -> None:
    interactor = await dishka_request.get(MoveScheduleEvent)
    schedule_gateway = await dishka_request.get(ScheduleEntryGateway)
    changes_gateway = await dishka_request.get(ScheduleChangeGateway)
    login(schedule_editor)

    event = _schedule_event(1, 1)
    other = _schedule_event(2, 2)
    await schedule_gateway.add(event)
    await schedule_gateway.add(other)
    await uow.commit()

    with pytest.raises(SameEventsAreNotAllowed):
        await interactor(
            MoveScheduleEventInput(
                event_id=event.id,
                place_after_entry_id=event.id,
            )
        )
    await uow.rollback()

    saved_event = await schedule_gateway.get_event(event.id)
    assert saved_event is not None
    assert saved_event.order == 1
    assert (
        await changes_gateway.read_list_schedule_changes(
            pagination=CursorPagination(limit=100)
        )
        == []
    )
    assert [(m.subject, m.payload) for m in await outbox.fetch_unpublished(1000)] == []


async def test_move_raises_when_moved_event_not_found(
    dishka_request: AsyncContainer,
    schedule_editor: User,
    login: Callable[[User], None],
    outbox: OutboxGateway,
    uow: UnitOfWork,
) -> None:
    interactor = await dishka_request.get(MoveScheduleEvent)
    schedule_gateway = await dishka_request.get(ScheduleEntryGateway)
    changes_gateway = await dishka_request.get(ScheduleChangeGateway)
    login(schedule_editor)

    anchor = _schedule_event(1, 1)
    await schedule_gateway.add(anchor)
    await uow.commit()

    unknown_event_id = ScheduleEntryId(UUID("00000000-0000-0000-0000-000000000000"))
    with pytest.raises(EventNotFound):
        await interactor(
            MoveScheduleEventInput(
                event_id=unknown_event_id,
                place_after_entry_id=anchor.id,
            )
        )
    await uow.rollback()

    assert (
        await changes_gateway.read_list_schedule_changes(
            pagination=CursorPagination(limit=100)
        )
        == []
    )
    assert [(m.subject, m.payload) for m in await outbox.fetch_unpublished(1000)] == []


async def test_move_raises_when_target_event_not_found(
    dishka_request: AsyncContainer,
    schedule_editor: User,
    login: Callable[[User], None],
    outbox: OutboxGateway,
    uow: UnitOfWork,
) -> None:
    interactor = await dishka_request.get(MoveScheduleEvent)
    schedule_gateway = await dishka_request.get(ScheduleEntryGateway)
    changes_gateway = await dishka_request.get(ScheduleChangeGateway)
    login(schedule_editor)

    event = _schedule_event(1, 1)
    await schedule_gateway.add(event)
    await uow.commit()

    unknown_event_id = ScheduleEntryId(UUID("00000000-0000-0000-0000-000000000000"))
    with pytest.raises(EventNotFound):
        await interactor(
            MoveScheduleEventInput(
                event_id=event.id,
                place_after_entry_id=unknown_event_id,
            )
        )
    await uow.rollback()

    saved_event = await schedule_gateway.get_event(event.id)
    assert saved_event is not None
    assert saved_event.order == 1
    assert (
        await changes_gateway.read_list_schedule_changes(
            pagination=CursorPagination(limit=100)
        )
        == []
    )
    assert [(m.subject, m.payload) for m in await outbox.fetch_unpublished(1000)] == []


async def test_move_without_permission_raises_access_denied(
    dishka_request: AsyncContainer,
    visitor: User,
    login: Callable[[User], None],
    outbox: OutboxGateway,
    uow: UnitOfWork,
) -> None:
    interactor = await dishka_request.get(MoveScheduleEvent)
    schedule_gateway = await dishka_request.get(ScheduleEntryGateway)
    changes_gateway = await dishka_request.get(ScheduleChangeGateway)
    login(visitor)

    first = _schedule_event(1, 1)
    second = _schedule_event(2, 2)
    await schedule_gateway.add(first)
    await schedule_gateway.add(second)
    await uow.commit()

    with pytest.raises(AccessDenied):
        await interactor(
            MoveScheduleEventInput(
                event_id=first.id,
                place_after_entry_id=second.id,
            )
        )

    saved_first = await schedule_gateway.get_event(first.id)
    assert saved_first is not None
    assert saved_first.order == 1
    assert (
        await changes_gateway.read_list_schedule_changes(
            pagination=CursorPagination(limit=100)
        )
        == []
    )
    assert [(m.subject, m.payload) for m in await outbox.fetch_unpublished(1000)] == []


async def test_move_twice_in_a_row_raises_too_fast(
    dishka_request: AsyncContainer,
    schedule_editor: User,
    login: Callable[[User], None],
    outbox: OutboxGateway,
    uow: UnitOfWork,
) -> None:
    interactor = await dishka_request.get(MoveScheduleEvent)
    schedule_gateway = await dishka_request.get(ScheduleEntryGateway)
    changes_gateway = await dishka_request.get(ScheduleChangeGateway)
    login(schedule_editor)

    first = _schedule_event(1, 1)
    second = _schedule_event(2, 2)
    third = _schedule_event(3, 3)
    fourth = _schedule_event(4, 4)
    for event in (first, second, third, fourth):
        await schedule_gateway.add(event)
    await uow.commit()

    await interactor(
        MoveScheduleEventInput(
            event_id=first.id,
            place_after_entry_id=second.id,
        )
    )
    with pytest.raises(ScheduleEditTooFast):
        await interactor(
            MoveScheduleEventInput(
                event_id=third.id,
                place_after_entry_id=fourth.id,
            )
        )

    saved_third = await schedule_gateway.get_event(third.id)
    assert saved_third is not None
    assert saved_third.order == 3

    changes = await changes_gateway.read_list_schedule_changes(
        pagination=CursorPagination(limit=100)
    )
    assert len(changes) == 1
    assert changes[0].changed_event is not None
    assert changes[0].changed_event.id == first.id
    assert [
        (m.subject, m.payload) for m in await outbox.fetch_unpublished(1000)
    ] == as_outbox(ScheduleChangeCreated(schedule_change_id=changes[0].id))


async def test_move_is_allowed_again_once_the_cooldown_has_passed(
    dishka_request: AsyncContainer,
    schedule_editor: User,
    login: Callable[[User], None],
    uow: UnitOfWork,
) -> None:
    interactor = await dishka_request.get(MoveScheduleEvent)
    schedule_gateway = await dishka_request.get(ScheduleEntryGateway)
    login(schedule_editor)

    first = _schedule_event(1, 1)
    second = _schedule_event(2, 2)
    third = _schedule_event(3, 3)
    fourth = _schedule_event(4, 4)
    for event in (first, second, third, fourth):
        await schedule_gateway.add(event)
    await uow.commit()

    await interactor(
        MoveScheduleEventInput(event_id=first.id, place_after_entry_id=second.id)
    )
    session = await dishka_request.get(AsyncSession)
    await session.execute(
        update(ScheduleChangeORM).values(
            created_at=ScheduleChangeORM.created_at - timedelta(hours=1)
        )
    )

    await interactor(
        MoveScheduleEventInput(event_id=third.id, place_after_entry_id=fourth.id)
    )

    moved_third = await schedule_gateway.get_event(third.id)
    assert moved_third is not None
    assert moved_third.order > 4


async def test_move_to_the_top_of_a_block_records_the_block_start(
    dishka_request: AsyncContainer,
    schedule_editor: User,
    login: Callable[[User], None],
    uow: UnitOfWork,
) -> None:
    interactor = await dishka_request.get(MoveScheduleEvent)
    schedule_gateway = await dishka_request.get(ScheduleEntryGateway)
    changes_gateway = await dishka_request.get(ScheduleChangeGateway)
    login(schedule_editor)

    opening = _schedule_event(4, 0.5)
    first = _schedule_event(1, 1)
    moved = _schedule_event(2, 2)
    block = ScheduleBlockStart(
        id=generate_schedule_entry_id(), title="Караоке", order=3
    )
    in_block = _schedule_event(3, 4)
    for entry in (opening, first, moved, block, in_block):
        await schedule_gateway.add(entry)
    await uow.commit()

    await interactor(
        MoveScheduleEventInput(event_id=moved.id, place_after_entry_id=block.id)
    )

    saved = await schedule_gateway.get_event(moved.id)
    assert saved is not None
    assert saved.order == 3.5

    changes = await changes_gateway.read_list_schedule_changes(
        pagination=CursorPagination(limit=100)
    )
    assert changes[0].related_entry is not None
    assert changes[0].related_entry.id == first.id


async def test_a_block_start_is_not_an_event_to_move(
    dishka_request: AsyncContainer,
    schedule_editor: User,
    login: Callable[[User], None],
    uow: UnitOfWork,
) -> None:
    interactor = await dishka_request.get(MoveScheduleEvent)
    schedule_gateway = await dishka_request.get(ScheduleEntryGateway)
    login(schedule_editor)

    block = ScheduleBlockStart(
        id=generate_schedule_entry_id(), title="Караоке", order=1
    )
    event = _schedule_event(1, 2)
    for entry in (block, event):
        await schedule_gateway.add(entry)
    await uow.commit()

    with pytest.raises(EventNotFound):
        await interactor(
            MoveScheduleEventInput(event_id=block.id, place_after_entry_id=event.id)
        )


async def test_move_repeat_is_a_no_op_inside_the_cooldown(
    dishka_request: AsyncContainer,
    schedule_editor: User,
    login: Callable[[User], None],
    outbox: OutboxGateway,
    uow: UnitOfWork,
) -> None:
    interactor = await dishka_request.get(MoveScheduleEvent)
    schedule_gateway = await dishka_request.get(ScheduleEntryGateway)
    changes_gateway = await dishka_request.get(ScheduleChangeGateway)
    login(schedule_editor)

    first = _schedule_event(1, 1)
    second = _schedule_event(2, 2)
    third = _schedule_event(3, 3)
    for event in (first, second, third):
        await schedule_gateway.add(event)
    await uow.commit()

    data = MoveScheduleEventInput(event_id=first.id, place_after_entry_id=second.id)
    await interactor(data)
    moved = await schedule_gateway.get_event(first.id)
    assert moved is not None
    order_after_first_move = moved.order

    await interactor(data)

    unmoved = await schedule_gateway.get_event(first.id)
    assert unmoved is not None
    assert unmoved.order == order_after_first_move
    changes = await changes_gateway.read_list_schedule_changes(
        pagination=CursorPagination(limit=100)
    )
    assert len(changes) == 1
    assert [
        (m.subject, m.payload) for m in await outbox.fetch_unpublished(1000)
    ] == as_outbox(ScheduleChangeCreated(schedule_change_id=changes[0].id))


async def test_move_without_a_neighbour_places_the_event_first(
    dishka_request: AsyncContainer,
    schedule_editor: User,
    login: Callable[[User], None],
    uow: UnitOfWork,
) -> None:
    interactor = await dishka_request.get(MoveScheduleEvent)
    schedule_gateway = await dishka_request.get(ScheduleEntryGateway)
    changes_gateway = await dishka_request.get(ScheduleChangeGateway)
    login(schedule_editor)

    first = _schedule_event(1, 1)
    second = _schedule_event(2, 2)
    third = _schedule_event(3, 3)
    for event in (first, second, third):
        await schedule_gateway.add(event)
    await uow.commit()

    await interactor(
        MoveScheduleEventInput(event_id=third.id, place_after_entry_id=None)
    )

    saved = await schedule_gateway.get_event(third.id)
    assert saved is not None
    assert saved.order == 0
    changes = await changes_gateway.read_list_schedule_changes(
        pagination=CursorPagination(limit=100)
    )
    assert changes[0].related_entry is not None
    assert changes[0].related_entry.id == second.id


async def test_move_to_the_top_when_already_first_is_a_no_op(
    dishka_request: AsyncContainer,
    schedule_editor: User,
    login: Callable[[User], None],
    uow: UnitOfWork,
) -> None:
    interactor = await dishka_request.get(MoveScheduleEvent)
    schedule_gateway = await dishka_request.get(ScheduleEntryGateway)
    changes_gateway = await dishka_request.get(ScheduleChangeGateway)
    login(schedule_editor)

    first = _schedule_event(1, 1)
    second = _schedule_event(2, 2)
    for event in (first, second):
        await schedule_gateway.add(event)
    await uow.commit()

    await interactor(
        MoveScheduleEventInput(event_id=first.id, place_after_entry_id=None)
    )

    saved = await schedule_gateway.get_event(first.id)
    assert saved is not None
    assert saved.order == 1
    changes = await changes_gateway.read_list_schedule_changes(
        pagination=CursorPagination(limit=100)
    )
    assert changes == []
