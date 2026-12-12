import asyncio

import pytest

from fanfan.adapters.config.models import EnvConfig
from fanfan.adapters.debug.config import DebugConfig
from fanfan.main import web
from fanfan.presentation.web import factory
from tests.fixtures import config


class _StartupObserved(Exception):
    """Stop Uvicorn before it binds a socket."""


def test_production_telemetry_starts_in_server_loop(
    monkeypatch: pytest.MonkeyPatch,
) -> None:
    settings = EnvConfig.model_construct(
        debug=DebugConfig(enabled=False),
        web=config.TestConfigProvider().get_web_config(),
    )

    def observe_init(service_name: str, config: EnvConfig) -> None:
        assert service_name == "web"
        assert config is settings
        assert asyncio.get_running_loop().is_running()
        raise _StartupObserved

    monkeypatch.setattr(web, "get_config", lambda: settings)
    monkeypatch.setattr(factory, "init", observe_init)
    with pytest.raises(_StartupObserved):
        web.main()
