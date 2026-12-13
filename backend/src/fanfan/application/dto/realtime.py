from dataclasses import dataclass, field
from enum import StrEnum
from typing import Any, Literal


class SSEEventName(StrEnum):
    """Canonical names for every Server-Sent Event the backend emits.

    Published in the OpenAPI spec as the `GET /events` item's `event` type, so
    the generated `SseEventName` union checks the frontend's `SSEEventMap`.

    Use snake_case names such as <entity>_<event>.
    """

    CONNECTION_ESTABLISHED = "connection_established"
    PING = "ping"
    SCHEDULE_UPDATED = "schedule_updated"
    NOTIFICATION_CREATED = "notification_created"
    SYNC_RUN_UPDATED = "sync_run_updated"
    CONFIG_UPDATED = "config_updated"


type Invalidation = Literal[
    SSEEventName.SCHEDULE_UPDATED,
    SSEEventName.CONFIG_UPDATED,
    SSEEventName.SYNC_RUN_UPDATED,
]


@dataclass(slots=True, frozen=True)
class SSEMessage:
    event_name: SSEEventName
    data: dict[str, Any] = field(default_factory=dict)
