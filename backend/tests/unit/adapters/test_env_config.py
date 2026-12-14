import logging
import os
from pathlib import Path

import pytest
from dotenv import dotenv_values
from pydantic import ValidationError

from fanfan.adapters.config import parsers
from fanfan.adapters.config.parsers import get_config, get_database_config
from fanfan.common.paths import REPO_ROOT

pytestmark = pytest.mark.unit

TEMPLATE = REPO_ROOT / ".env.example"
SMTP = {
    "MAIL__USERNAME": "mailer",
    "MAIL__PASSWORD": "test-password",
    "MAIL__HOST": "smtp.example.org",
    "MAIL__PORT": "587",
    "MAIL__SENDER": "Fan <fan@example.org>",
}


@pytest.fixture(autouse=True)
def isolated_env(monkeypatch: pytest.MonkeyPatch) -> None:
    monkeypatch.setattr(os, "environ", {"ENV_FILE": str(TEMPLATE)})


@pytest.fixture
def production() -> None:
    os.environ.update(
        SMTP,
        APP_ENV="prod",
        WEB__COOKIE_SECURE="true",
        WEB__SECRET_KEY="x" * 32,
        WEB__PUBLIC_URL="https://example.org/",
    )


def test_template_keys_are_consumed() -> None:
    config = get_config()
    for key in dotenv_values(TEMPLATE):
        if key.startswith(("PUBLIC_", "SENTRY_")) or key in {
            "DEBUG__SENTRY_AUTH_TOKEN",
            "SVELTE_DEVTOOLS",
        }:
            continue
        section, _, field = key.lower().partition("__")
        name = "env" if section == "app_env" else section
        assert name in config.model_fields_set, key
        if field:
            assert field in getattr(config, name).model_fields_set, key


def test_dev_defaults_respect_explicit_overrides() -> None:
    debug = get_config().debug
    assert debug.enabled
    assert not debug.json_logs
    assert debug.logging_level == logging.DEBUG

    os.environ.update(DEBUG__ENABLED="false", DEBUG__JSON_LOGS="true", WEB__PORT="9000")
    config = get_config()
    assert not config.debug.enabled
    assert config.debug.json_logs
    assert config.web.port == 9000


@pytest.mark.usefixtures("production")
def test_production_defaults() -> None:
    debug = get_config().debug
    assert not debug.enabled
    assert debug.json_logs
    assert debug.logging_level == logging.INFO


@pytest.mark.usefixtures("production")
@pytest.mark.parametrize(
    ("key", "value"),
    [
        ("DEBUG__ENABLED", "true"),
        ("WEB__COOKIE_SECURE", "false"),
        ("WEB__PUBLIC_URL", "http://example.org"),
        ("WEB__SECRET_KEY", ""),
        ("WEB__SECRET_KEY", "change-me-long-random-string"),
        ("WEB__SECRET_KEY", " " * 32),
    ],
)
def test_unsafe_production_config(key: str, value: str) -> None:
    os.environ[key] = value
    with pytest.raises(ValidationError, match=key):
        get_config()


@pytest.mark.usefixtures("production")
@pytest.mark.parametrize("env", ["staging", "prod"])
def test_log_only_mail_is_dev_only(env: str) -> None:
    os.environ["APP_ENV"] = env
    for key in SMTP:
        del os.environ[key]
    with pytest.raises(ValidationError, match="MAIL"):
        get_config()


def test_validation_error_hides_incomplete_mail_password() -> None:
    os.environ["MAIL__PASSWORD"] = "private-marker"
    with pytest.raises(ValidationError, match=r"mail\.host") as exc:
        get_config()
    assert "private-marker" not in str(exc.value)


def test_database_only_loads_selected_file(tmp_path: Path) -> None:
    path = tmp_path / "migration.env"
    path.write_text("DB__URL=postgresql://test:test@db/fan\nWEB__PORT=invalid\n")
    os.environ["ENV_FILE"] = str(path)
    assert get_database_config().psycopg_dsn() == "postgresql://test:test@db/fan"


@pytest.mark.parametrize(
    ("key", "value"),
    [
        ("WEB__PORT", "65536"),
        ("WEB__SESSION_TTL_SECONDS", "0"),
        ("WEB__SESSION_TOUCH_THRESHOLD_SECONDS", "-1"),
        ("DB__PORT", "0"),
        ("DB__LOCK_TIMEOUT", "-1"),
        ("DB__STATEMENT_TIMEOUT", "-1"),
        ("DB__IDLE_IN_TRANSACTION_SESSION_TIMEOUT", "-1"),
    ],
)
def test_invalid_bounds(key: str, value: str) -> None:
    os.environ[key] = value
    with pytest.raises(ValidationError, match=key.lower().replace("__", r"\.")):
        get_config()


def test_checkout_env_is_independent_of_cwd(
    tmp_path: Path, monkeypatch: pytest.MonkeyPatch
) -> None:
    del os.environ["ENV_FILE"]
    monkeypatch.setattr(parsers, "REPO_ROOT", tmp_path)
    backend = tmp_path / "backend"
    backend.mkdir()
    (tmp_path / ".env").write_bytes(TEMPLATE.read_bytes())
    (backend / ".env").write_text("APP_ENV=invalid")
    for cwd in (tmp_path, backend):
        monkeypatch.chdir(cwd)
        assert get_config().debug.enabled


def test_database_error_hides_invalid_dsn(tmp_path: Path) -> None:
    os.environ.update(ENV_FILE=str(tmp_path / "missing"), DB__URL="private-marker")
    with pytest.raises(ValidationError, match=r"db\.url") as exc:
        get_database_config()
    assert "private-marker" not in str(exc.value)


@pytest.mark.parametrize(
    ("key", "value", "missing"),
    [
        ("WEB__ENABLED_OAUTH_PROVIDERS", '["telegram"]', "BOT"),
        ("WEB__ENABLED_OAUTH_PROVIDERS", '["vk"]', "VK"),
        ("SCHEDULER__SYNC_TCLOUD_CRON", "1 * * * *", "TCLOUD"),
        ("SCHEDULER__SYNC_COSPLAY2_CRON", "1 * * * *", "COSPLAY2"),
        ("SCHEDULER__JOB_RETENTION_CRON", "invalid", "job_retention_cron"),
    ],
)
def test_missing_integration(key: str, value: str, missing: str) -> None:
    os.environ[key] = value
    with pytest.raises(ValidationError, match=missing):
        get_config()


def test_default_config_needs_no_social_credentials() -> None:
    config = get_config()
    assert config.bot is None
    assert config.vk is None
    assert config.web.enabled_oauth_providers == []


def test_oauth_only_and_delivery_only() -> None:
    os.environ.update(
        WEB__ENABLED_OAUTH_PROVIDERS='["telegram"]',
        BOT__CLIENT_ID="test",
        BOT__CLIENT_SECRET="secret",
        VK__GROUP_TOKEN="token",
        VK__GROUP_ID="42",
    )
    config = get_config()
    assert config.bot
    assert config.bot.oauth_ready
    assert not config.bot.notifications_ready
    assert config.vk
    assert config.vk.notifications_ready
    assert not config.vk.oauth_ready


@pytest.mark.usefixtures("production")
def test_production_cookies_default_to_secure() -> None:
    del os.environ["WEB__COOKIE_SECURE"]
    assert get_config().web.cookie_secure
