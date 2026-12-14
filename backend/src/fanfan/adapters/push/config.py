from pathlib import Path

from pydantic import BaseModel, field_validator

from fanfan.common.paths import REPO_ROOT, SECRETS_DIR


class PushConfig(BaseModel):
    private_key_path: Path = SECRETS_DIR / "private_key.pem"
    public_key_path: Path = SECRETS_DIR / "public_key.pem"

    subscriber: str

    @field_validator("private_key_path", "public_key_path")
    @classmethod
    def _resolve_from_checkout(cls, path: Path) -> Path:
        return REPO_ROOT / path
