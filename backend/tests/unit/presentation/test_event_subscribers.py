import importlib
import pkgutil

import pytest
from dishka import make_async_container
from procrastinate import App, PsycopgConnector

import fanfan.application.commands
import fanfan.core.events
from fanfan.adapters.config.scheduler import SchedulerConfig
from fanfan.core.events.base import Message
from fanfan.presentation.tasks.handlers import MESSAGE_TYPES
from fanfan.presentation.tasks.schedules import register_schedules

pytestmark = pytest.mark.unit


def _all_message_types() -> list[type[Message]]:
    for package in (fanfan.core.events, fanfan.application.commands):
        for module in pkgutil.iter_modules(package.__path__):
            importlib.import_module(f"{package.__name__}.{module.name}")
    found: list[type[Message]] = []
    pending = list(Message.__subclasses__())
    while pending:
        message_type = pending.pop()
        pending.extend(message_type.__subclasses__())
        if "subject" not in vars(message_type):
            continue
        if message_type.__module__.startswith("fanfan."):
            found.append(message_type)
    return found


def test_every_message_has_one_registered_task() -> None:
    assert set(_all_message_types()) == set(MESSAGE_TYPES)
    assert len({message.subject for message in MESSAGE_TYPES}) == len(MESSAGE_TYPES)


def test_periodic_tasks_follow_config_and_local_time() -> None:
    app = App(connector=PsycopgConnector())
    config = SchedulerConfig(sync_tcloud_cron="5 6 * * *", job_retention_cron=" ")
    register_schedules(app, make_async_container(), config, "Europe/Moscow")
    tasks = app.periodic_registry.periodic_tasks
    assert {name for name, _ in tasks} == {
        "maintenance.recover",
        "maintenance.notifications",
        "maintenance.expired_state",
        "sync.tcloud",
    }
    sync = tasks["sync.tcloud", ""]
    assert str(sync.tzinfo) == "Europe/Moscow"
    assert sync.cron == "5 6 * * *"
