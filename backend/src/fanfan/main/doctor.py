"""Read-only checks shared by local development and the pulled backend image."""

import os
import re
import socket
from pathlib import Path

import click
from dotenv import dotenv_values
from pydantic import BaseModel
from pydantic_settings.exceptions import SettingsError

from fanfan.adapters.config.models import EnvConfig, Environment
from fanfan.adapters.config.parsers import resolve_env_file
from fanfan.common.paths import REPO_ROOT
from fanfan.main.bootstrap import GENERATED_SECRETS
from fanfan.main.generate_vapid import derive_public_key, verify_public_key

CONTAINER_UID = 999
MAX_PORT = 65535


def _check_public(config: EnvConfig, values: dict[str, str | None]) -> None:
    if (
        config.env is Environment.PROD
        and config.push.subscriber == "your-email@example.com"
    ):
        msg = "Set PUSH__SUBSCRIBER to a real contact email"
        raise ValueError(msg)
    site = values.get("PUBLIC_SITE_URL")
    if not site or site.rstrip("/") != str(config.web.public_url).rstrip("/"):
        msg = "Match PUBLIC_SITE_URL to WEB__PUBLIC_URL"
        raise ValueError(msg)


def _unknown_keys(root: Path, config: EnvConfig, keys: set[str]) -> list[str]:
    template = (root / ".env.example").read_text(encoding="utf-8")
    known = set(re.findall(r"(?m)^(?:# )?([A-Z0-9_]+)=", template))
    for name in EnvConfig.model_fields:
        section = getattr(config, name)
        if isinstance(section, BaseModel):
            known.update(
                f"{name}__{field}".upper() for field in type(section).model_fields
            )
    return [
        f"Warning: unknown setting {key}"
        for key in sorted(keys - known)
        if re.fullmatch(r"[A-Z0-9_]+", key)
    ]


def _port_warnings(values: dict[str, str | None]) -> list[str]:
    warnings = []
    for key, default in (
        ("API_PORT", "8000"),
        ("FRONTEND_PORT", "3000"),
        ("DB__PORT", "5432"),
    ):
        raw = values.get(key) or default
        if (
            not raw.isdecimal()
            or len(raw) > len(str(MAX_PORT))
            or not 1 <= int(raw) <= MAX_PORT
        ):
            msg = f"Invalid port for {key}"
            raise ValueError(msg)
        port = int(raw)
        try:
            with socket.socket() as sock:
                sock.bind(("127.0.0.1", port))
        except OSError:
            warnings.append(f"Warning: {key} port {port} in use or unavailable")
    return warnings


def _check_keys(config: EnvConfig, root: Path) -> list[str]:
    private = config.push.private_key_path
    pem = config.push.public_key_path
    if "private_key_path" not in config.push.model_fields_set:
        private = root / "secrets/private_key.pem"
    if "public_key_path" not in config.push.model_fields_set:
        pem = root / "secrets/public_key.pem"
    _, key = derive_public_key(private)
    verify_public_key(pem, key)
    warnings = []
    if os.name == "posix":
        if private.stat().st_mode & 0o077:
            warnings.append("Warning: restrict VAPID private key access to its owner")
        if private.stat().st_uid != CONTAINER_UID:
            warnings.append(
                "Warning: verify that container UID 999 can read the VAPID keys"
            )
    return warnings


def _checked_env_file(root: Path, *, production: bool) -> Path | None:
    path = resolve_env_file(root)
    if path is not None and path.is_file():
        return path
    if os.getenv("ENV_FILE"):
        msg = "ENV_FILE does not point to a readable file."
        raise ValueError(msg)
    if not production:
        msg = "Missing .env. Run just bootstrap."
        raise ValueError(msg)
    return None


def check_environment(root: Path, *, production: bool = False) -> list[str]:
    path = _checked_env_file(root, production=production)
    file_values = dotenv_values(path) if path is not None else {}
    values = {**file_values, **os.environ}
    config = EnvConfig(_env_file=path)
    if production and config.env is not Environment.PROD:
        msg = "Deployment requires APP_ENV=prod"
        raise ValueError(msg)
    for name, placeholder in GENERATED_SECRETS.items():
        if values.get(name) == placeholder:
            msg = f"Replace the {name} placeholder before starting"
            raise ValueError(msg)

    _check_public(config, values)
    report = _check_keys(config, root)
    if not production and path is not None:
        report.extend(_unknown_keys(root, config, set(file_values)))
        report.extend(_port_warnings(values))
        if os.name == "posix" and path.stat().st_mode & 0o077:
            report.append(
                "Warning: restrict the selected env file permissions to mode 600"
            )
    report.append(f"Configuration valid for {config.env}. VAPID keys match.")
    report.append("SMTP configured" if config.mail else "Development email in API logs")
    report.append(
        "OAuth providers: " + (", ".join(config.web.enabled_oauth_providers) or "none")
    )
    telegram = config.bot and config.bot.notifications_ready
    vk = config.vk and config.vk.notifications_ready
    report.append("Telegram delivery enabled" if telegram else "Telegram delivery off")
    report.append("VK delivery enabled" if vk else "VK delivery off")
    return report


@click.command()
@click.option("--production", is_flag=True)
def main(*, production: bool) -> None:
    try:
        for line in check_environment(REPO_ROOT, production=production):
            click.echo(line)
    except (ValueError, TypeError, OSError, SettingsError) as exc:
        raise click.ClickException(str(exc)) from None


if __name__ == "__main__":
    main()
