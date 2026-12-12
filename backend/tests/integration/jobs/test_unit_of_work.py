from typing import ClassVar

import pytest

from fanfan.adapters.db.uow import UnitOfWork
from fanfan.application.commands.base import Command
from tests.fixtures.jobs import QueuedJobs
from tests.integration.conftest import as_jobs

pytestmark = [
    pytest.mark.asyncio,
    pytest.mark.integration,
]


class _DummyCommand(Command):
    subject: ClassVar[str] = "cmd.tests.dummy"

    value: int


async def _stored(jobs: QueuedJobs) -> list[tuple[str, dict[str, object]]]:
    return [(m.subject, m.payload) for m in await jobs.pending(1000)]


async def test_enqueued_command_is_stored_on_commit(
    uow: UnitOfWork, jobs: QueuedJobs
) -> None:
    command = _DummyCommand(value=1)

    uow.enqueue(command)
    await uow.commit()

    assert await _stored(jobs) == as_jobs(command)


async def test_rolled_back_command_is_never_stored(
    uow: UnitOfWork, jobs: QueuedJobs
) -> None:
    uow.enqueue(_DummyCommand(value=1))
    await uow.rollback()
    await uow.commit()

    assert await _stored(jobs) == []


async def test_command_is_stored_once_across_commits(
    uow: UnitOfWork, jobs: QueuedJobs
) -> None:
    command = _DummyCommand(value=1)

    uow.enqueue(command)
    await uow.commit()
    await uow.commit()

    assert await _stored(jobs) == as_jobs(command)
