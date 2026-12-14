"""Prepare the local checkout. Existing credentials always take precedence."""

import re
import secrets
from io import StringIO
from pathlib import Path
from tempfile import NamedTemporaryFile
from typing import override

from dotenv import dotenv_values
from pydantic_settings import BaseSettings, PydanticBaseSettingsSource

from fanfan.adapters.config.models import EnvConfig
from fanfan.main.generate_vapid import prepare_vapid_keys

GENERATED_SECRETS = {
    "DB__PASSWORD": "change-me-db-password",
    "WEB__SECRET_KEY": "change-me-long-random-string",
    "ALTCHA__HMAC_KEY": "change-me-altcha-hmac-key",
}


class _FileConfig(EnvConfig):
    """Validate the saved file in isolation from the developer's shell."""

    @classmethod
    @override
    def settings_customise_sources(
        cls,
        settings_cls: type[BaseSettings],
        init_settings: PydanticBaseSettingsSource,
        env_settings: PydanticBaseSettingsSource,
        dotenv_settings: PydanticBaseSettingsSource,
        file_secret_settings: PydanticBaseSettingsSource,
    ) -> tuple[PydanticBaseSettingsSource, ...]:
        return (dotenv_settings,)


def _set_value(text: str, key: str, value: str) -> str:
    pattern = rf"(?m)^[ \t]*(?:export[ \t]+)?{key}[ \t]*=.*$"
    updated, count = re.subn(pattern, f"{key}={value}", text)
    if count > 1:
        msg = f"Duplicate {key} in .env"
        raise ValueError(msg)
    if count == 0:
        return f"{text.rstrip()}\n{key}={value}\n"
    return updated


def _fill_secrets(text: str, *, fresh: bool) -> str:
    values = dotenv_values(stream=StringIO(text), interpolate=False)
    for key, placeholder in GENERATED_SECRETS.items():
        if values.get(key) == placeholder:
            text = _set_value(text, key, secrets.token_hex(32))
        elif fresh or not (values.get(key) or "").strip():
            msg = f"Missing {key}. Restore it or check the template before retrying."
            raise ValueError(msg)
    return text


def _save_env(path: Path, text: str, *, fresh: bool) -> None:
    with NamedTemporaryFile(dir=path.parent, delete_on_close=False) as tmp:
        tmp.write(text.encode())
        tmp.close()
        _FileConfig(_env_file=tmp.name)
        if fresh:
            path.hardlink_to(tmp.name)
        elif path.read_bytes() != text.encode():
            Path(tmp.name).replace(path)
        else:
            path.chmod(0o600)


def bootstrap(root: Path) -> None:
    env = root / ".env"
    fresh = not env.exists()
    source = root / ".env.example" if fresh else env
    original = source.read_text(encoding="utf-8")
    text = _fill_secrets(original, fresh=fresh)
    prepare_vapid_keys(root / "secrets", allow_new=fresh or text != original)
    _save_env(env, text, fresh=fresh)
