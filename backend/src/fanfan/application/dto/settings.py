from datetime import datetime

from pydantic import BaseModel, ConfigDict, Field


class AppSettingsDTO(BaseModel):
    """Organizer view of AppSettings at GET /settings.

    Flat, with the same field names `UpdateAppSettingsInput` takes, so what the
    page reads it can send back as is.
    """

    festival_starts_at: datetime
    festival_ends_at: datetime
    quest_enabled: bool
    quest_max_award: int = Field(ge=1)
    quest_cancel_window_minutes: int = Field(ge=0)


class PublicNotificationsDTO(BaseModel):
    vapid_public_key: str | None
    telegram_enabled: bool
    telegram_bot_username: str | None
    vk_enabled: bool
    vk_group_id: int | None


class PublicDeploymentDTO(BaseModel):
    timezone: str
    notifications: PublicNotificationsDTO


class PublicConfigDTO(BaseModel):
    """Public, unauthenticated projection of AppSettings served at GET /config.

    Deliberately omits `limits` (ADR-0008 projection tuning is organizer-only).
    Carries the raw `festival_starts_at` and `festival_ends_at` so the client can
    run the live countdown and pick its before/during/after phase itself — flipping at
    each boundary without provoking a 403 on a guarded endpoint. Voting
    availability is intentionally not here: the UI reads it per-user from
    GET /voting/status (which already reflects the time range as a DISABLED
    state), so a second public copy would only be a redundant source of truth to
    drift.
    """

    model_config = ConfigDict(from_attributes=True)

    festival_starts_at: datetime
    festival_ends_at: datetime
    quest_enabled: bool
    quest_max_award: int
    schedule_changeover_seconds: int
    deployment: PublicDeploymentDTO
