import os
from pathlib import Path

from fanfan.adapters.config.models import DatabaseSettings, EnvConfig
from fanfan.adapters.db.config import DatabaseConfig
from fanfan.common.paths import BACKEND_DIR, REPO_ROOT


def resolve_env_file(root: Path) -> Path | None:
    if override := os.getenv("ENV_FILE"):
        return Path(override)
    # Compose injects the environment directly. Only the checkout has a shared file.
    return root / ".env" if BACKEND_DIR.name == "backend" else None


def get_config() -> EnvConfig:
    return EnvConfig(_env_file=resolve_env_file(REPO_ROOT))


def get_database_config() -> DatabaseConfig:
    return DatabaseSettings(_env_file=resolve_env_file(REPO_ROOT)).db
