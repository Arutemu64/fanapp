import os
from pathlib import Path
from shutil import copyfile

import pytest
from dotenv import dotenv_values

from fanfan.common.paths import REPO_ROOT
from fanfan.main.bootstrap import bootstrap
from fanfan.main.generate_vapid import write_vapid_keys

PRIVATE = "secrets/private_key.pem"
PUBLIC = "secrets/public_key.pem"


@pytest.fixture
def checkout(tmp_path: Path, monkeypatch: pytest.MonkeyPatch) -> Path:
    monkeypatch.setattr(os, "environ", {})
    copyfile(REPO_ROOT / ".env.example", tmp_path / ".env.example")
    bootstrap(tmp_path)
    return tmp_path


def test_rerun_preserves_secrets_and_recovers_public_key(checkout: Path) -> None:
    env = checkout / ".env"
    private = checkout / PRIVATE
    public = checkout / PUBLIC
    original = env.read_bytes(), private.read_bytes(), public.read_bytes()
    public.unlink()
    bootstrap(checkout)
    bootstrap(checkout)
    assert original == (env.read_bytes(), private.read_bytes(), public.read_bytes())
    if os.name == "posix":
        assert env.stat().st_mode & 0o077 == private.stat().st_mode & 0o077 == 0


def test_missing_private_key_requires_recovery(checkout: Path) -> None:
    (checkout / PRIVATE).unlink()
    with pytest.raises(ValueError, match="private"):
        bootstrap(checkout)
    assert not (checkout / PRIVATE).exists()


def test_incomplete_file_is_preserved(checkout: Path) -> None:
    env = checkout / ".env"
    env.write_text("APP_ENV=dev\n")
    with pytest.raises(ValueError, match="DB__PASSWORD"):
        bootstrap(checkout)
    assert env.read_text() == "APP_ENV=dev\n"


def test_wrong_key_pair(checkout: Path) -> None:
    other = checkout / "other"
    other.mkdir()
    copyfile(checkout / ".env.example", other / ".env.example")
    bootstrap(other)
    copyfile(other / PUBLIC, checkout / PUBLIC)
    with pytest.raises(ValueError, match="VAPID"):
        bootstrap(checkout)


def test_frontend_does_not_need_a_copy_of_the_key(checkout: Path) -> None:
    assert "PUBLIC_VAPID_KEY" not in dotenv_values(checkout / ".env")


def test_standalone_generator_refuses_rotation(checkout: Path) -> None:
    private = checkout / PRIVATE
    original = private.read_bytes()
    with pytest.raises(FileExistsError):
        write_vapid_keys(checkout / "secrets")
    assert private.read_bytes() == original


def test_invalid_file_is_not_replaced(checkout: Path) -> None:
    env = checkout / ".env"
    invalid = env.read_text() + "WEB__PORT=invalid\n"
    env.write_text(invalid)
    with pytest.raises(ValueError, match=r"web\.port"):
        bootstrap(checkout)
    assert env.read_text() == invalid


def test_shell_cannot_mask_missing_file_config(checkout: Path) -> None:
    env = checkout / ".env"
    env.write_text(env.read_text().replace("APP_ENV=dev", ""))
    os.environ["APP_ENV"] = "dev"
    with pytest.raises(ValueError, match="APP_ENV"):
        bootstrap(checkout)
