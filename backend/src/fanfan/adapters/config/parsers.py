import os
from pathlib import Path

from fanfan.adapters.config.models import DatabaseSettings, EnvConfig
from fanfan.adapters.db.config import DatabaseConfig
from fanfan.common.paths import BACKEND_DIR, REPO_ROOT


def _env_file() -> Path | None:
    if override := os.getenv("ENV_FILE"):
        return Path(override)
    # Compose injects the environment directly. Only the checkout has a shared file.
    return REPO_ROOT / ".env" if BACKEND_DIR.name == "backend" else None


def get_config() -> EnvConfig:
    return EnvConfig(_env_file=_env_file())


def get_database_config() -> DatabaseConfig:
    return DatabaseSettings(_env_file=_env_file()).db
