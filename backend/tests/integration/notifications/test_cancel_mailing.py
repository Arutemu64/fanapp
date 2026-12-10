from collections.abc import Callable
from uuid import uuid7

import pytest
from dishka import AsyncContainer

from fanfan.adapters.db.gateways.mailings import MailingGateway
from fanfan.adapters.db.gateways.outbox import OutboxGateway
from fanfan.adapters.db.uow import UnitOfWork
from fanfan.application.commands.notifications import CancelMailingCommand
from fanfan.application.interactors.notifications.mailings import (
    CancelMailing,
    CancelMailingInput,
)
from fanfan.core.exceptions.base import AccessDenied
from fanfan.core.exceptions.notifications import (
    MailingAlreadyCancelled,
    MailingNotFound,
)
from fanfan.core.models.mailing import Mailing
from fanfan.core.models.user import User
from fanfan.core.vo.ids import MailingId
from fanfan.core.vo.notification import MailingStatus
from tests.integration.conftest import as_outbox, make_broadcaster

pytestmark = [
    pytest.mark.asyncio,
    pytest.mark.integration,
]


async def test_cancel_mailing_marks_cancelled_and_enqueues_command(
    dishka_request: AsyncContainer,
    login: Callable[[User], None],
    outbox: OutboxGateway,
    uow: UnitOfWork,
) -> None:
    interactor = await dishka_request.get(CancelMailing)
    mailing_gateway = await dishka_request.get(MailingGateway)
    broadcaster = await make_broadcaster(dishka_request, uow)
    login(broadcaster)

    mailing = Mailing.create(by_user_id=broadcaster.id)
    await mailing_gateway.add(mailing)
    await uow.commit()

    await interactor(CancelMailingInput(mailing_id=mailing.id))

    stored = await mailing_gateway.get(mailing.id, lock=False)
    assert stored is not None
    assert stored.status is MailingStatus.CANCELLED
    assert [
        (m.subject, m.payload) for m in await outbox.fetch_unpublished(1000)
    ] == as_outbox(CancelMailingCommand(mailing_id=mailing.id))


async def test_cancel_mailing_twice_raises_already_cancelled(
    dishka_request: AsyncContainer,
    login: Callable[[User], None],
    uow: UnitOfWork,
) -> None:
    interactor = await dishka_request.get(CancelMailing)
    mailing_gateway = await dishka_request.get(MailingGateway)
    broadcaster = await make_broadcaster(dishka_request, uow)
    login(broadcaster)

    mailing = Mailing.create(by_user_id=broadcaster.id)
    await mailing_gateway.add(mailing)
    await uow.commit()

    await interactor(CancelMailingInput(mailing_id=mailing.id))
    with pytest.raises(MailingAlreadyCancelled):
        await interactor(CancelMailingInput(mailing_id=mailing.id))
    await uow.rollback()


async def test_cancel_finished_mailing_recalls_it(
    dishka_request: AsyncContainer,
    login: Callable[[User], None],
    outbox: OutboxGateway,
    uow: UnitOfWork,
) -> None:
    """FINISHED means stored, not delivered, so a finished mailing can still be
    cancelled: that stops its remaining channel sends and clears the feeds."""
    interactor = await dishka_request.get(CancelMailing)
    mailing_gateway = await dishka_request.get(MailingGateway)
    broadcaster = await make_broadcaster(dishka_request, uow)
    login(broadcaster)

    mailing = Mailing.create(by_user_id=broadcaster.id)
    mailing.finish(3)
    await mailing_gateway.add(mailing)
    await uow.commit()

    await interactor(CancelMailingInput(mailing_id=mailing.id))

    stored = await mailing_gateway.get(mailing.id, lock=False)
    assert stored is not None
    assert stored.status is MailingStatus.CANCELLED
    assert [
        (m.subject, m.payload) for m in await outbox.fetch_unpublished(1000)
    ] == as_outbox(CancelMailingCommand(mailing_id=mailing.id))


async def test_cancel_missing_mailing_raises_not_found(
    dishka_request: AsyncContainer,
    login: Callable[[User], None],
    uow: UnitOfWork,
) -> None:
    interactor = await dishka_request.get(CancelMailing)
    broadcaster = await make_broadcaster(dishka_request, uow)
    login(broadcaster)

    with pytest.raises(MailingNotFound):
        await interactor(CancelMailingInput(mailing_id=MailingId(uuid7())))
    await uow.rollback()


async def test_cancel_mailing_without_permission_raises_access_denied(
    dishka_request: AsyncContainer,
    visitor: User,
    login: Callable[[User], None],
    uow: UnitOfWork,
) -> None:
    interactor = await dishka_request.get(CancelMailing)
    mailing_gateway = await dishka_request.get(MailingGateway)
    mailing = Mailing.create(by_user_id=visitor.id)
    await mailing_gateway.add(mailing)
    await uow.commit()

    login(visitor)
    with pytest.raises(AccessDenied):
        await interactor(CancelMailingInput(mailing_id=mailing.id))
    await uow.rollback()
