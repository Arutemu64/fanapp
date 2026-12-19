import asyncio
from collections.abc import Callable

import uvloop


def loop_factory() -> Callable[[], asyncio.AbstractEventLoop]:
    """Return the uvloop factory for every `asyncio.run` touching the database.

    Keeps worker, CLI, and Alembic on the same event loop uvicorn selects
    for the web process (ADR-0039).
    """
    return uvloop.new_event_loop
