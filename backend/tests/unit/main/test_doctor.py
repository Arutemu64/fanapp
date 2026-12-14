import os
from pathlib import Path
from shutil import copyfile

import pytest
from dotenv import dotenv_values

from fanfan.common.paths import REPO_ROOT
from fanfan.main.bootstrap import bootstrap
from fanfan.main.doctor import check_environment


@pytest.fixture
def local(tmp_path: Path, monkeypatch: pytest.MonkeyPatch) -> Path:
    monkeypatch.setattr(os, "environ", {})
    copyfile(REPO_ROOT / ".env.example", tmp_path / ".env.example")
    bootstrap(tmp_path)
    return tmp_path


def test_doctor_warns_about_obsolete_keys_without_values(local: Path) -> None:
    with (local / ".env").open("a") as env:
        env.write("NATS__PASSWORD=hidden-marker\n")
    report = "\n".join(check_environment(local))
    assert "NATS__PASSWORD" in report
    assert "hidden-marker" not in report


def test_doctor_rejects_configuration_drift(local: Path) -> None:
    with (local / ".env").open("a") as env:
        env.write("WEB__PUBLIC_URL=https://other.example.org\n")
    with pytest.raises(ValueError, match="PUBLIC_SITE_URL"):
        check_environment(local)


def test_production_doctor_rejects_dev(local: Path) -> None:
    with pytest.raises(ValueError, match="APP_ENV"):
        check_environment(local, production=True)


def test_deployment_checks_injected_environment(local: Path) -> None:
    os.environ.update(
        {
            key: value
            for key, value in dotenv_values(local / ".env").items()
            if value is not None
        }
    )
    os.environ.update(
        APP_ENV="prod",
        WEB__PUBLIC_URL="https://example.org/",
        PUBLIC_SITE_URL="https://example.org",
        PUSH__SUBSCRIBER="admin@example.org",
        PUSH__PRIVATE_KEY_PATH=str(local / "secrets/private_key.pem"),
        PUSH__PUBLIC_KEY_PATH=str(local / "secrets/public_key.pem"),
        MAIL__USERNAME="test",
        MAIL__PASSWORD="secret",
        MAIL__HOST="smtp.example.org",
        MAIL__PORT="587",
        MAIL__SENDER="Test <test@example.org>",
    )
    report = check_environment(local / "empty", production=True)
    assert "SMTP configured" in report
    os.environ["DB__PASSWORD"] = "change-me-db-password"
    with pytest.raises(ValueError, match="DB__PASSWORD"):
        check_environment(local / "empty", production=True)


def test_doctor_uses_selected_file_without_root_env(local: Path) -> None:
    selected = (local / ".env").rename(local / "alternate.env")
    os.environ["ENV_FILE"] = str(selected)
    with selected.open("a") as env:
        env.write("UNKNOWN_SETTING=hidden-marker\n")
    report = "\n".join(check_environment(local))
    assert "UNKNOWN_SETTING" in report
    assert "hidden-marker" not in report


def test_doctor_validates_selected_file_even_with_valid_root(local: Path) -> None:
    selected = local / "alternate.env"
    os.environ["ENV_FILE"] = str(selected)
    with pytest.raises(ValueError, match="ENV_FILE"):
        check_environment(local)
    copyfile(local / ".env", selected)
    with selected.open("a") as env:
        env.write("DB__PORT=0\n")
    with pytest.raises(ValueError, match=r"db\.port"):
        check_environment(local)
