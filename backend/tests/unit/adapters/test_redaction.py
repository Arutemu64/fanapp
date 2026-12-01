import logging
from unittest.mock import Mock

import pytest
import sentry_sdk
from fastapi import FastAPI
from httpx2 import ASGITransport, AsyncClient
from sentry_sdk.transport import Transport
from sentry_sdk.types import Event

from fanfan.adapters.debug.logging import SecretPathFilter
from fanfan.adapters.debug.redaction import redact_secret_paths
from fanfan.adapters.debug.telemetry import _scrub_sensitive_data, setup_telemetry

TOKEN = "s3cr3t-token"
WEBHOOK_URL = f"https://fan.test/api/webhooks/tcloud/{TOKEN}"


def test_redacts_the_ticketscloud_webhook_token() -> None:
    assert (
        redact_secret_paths(f"/api/webhooks/tcloud/{TOKEN}?x=1")
        == "/api/webhooks/tcloud/[Filtered]?x=1"
    )


def test_leaves_other_paths_alone() -> None:
    assert redact_secret_paths("/api/webhooks/festengine") == "/api/webhooks/festengine"


def test_access_log_line_hides_the_token() -> None:
    # The argument layout uvicorn's access logger uses.
    record = logging.LogRecord(
        name="uvicorn.access",
        level=logging.INFO,
        pathname=__file__,
        lineno=0,
        msg='%s - "%s %s HTTP/%s" %d',
        args=("127.0.0.1:1", "POST", f"/api/webhooks/tcloud/{TOKEN}", "1.1", 200),
        exc_info=None,
    )

    assert SecretPathFilter().filter(record)
    assert TOKEN not in record.getMessage()


def test_sentry_event_url_hides_the_token() -> None:
    event: Event = {"request": {"url": WEBHOOK_URL}}

    scrubbed = _scrub_sensitive_data(event)

    assert scrubbed["request"]["url"] == (
        "https://fan.test/api/webhooks/tcloud/[Filtered]"
    )


@pytest.mark.asyncio
async def test_sentry_streamed_request_spans_hide_the_webhook_token(
    monkeypatch: pytest.MonkeyPatch,
) -> None:
    transport = Mock(spec=Transport, parsed_dsn=None)
    monkeypatch.setattr("sentry_sdk.client.make_transport", lambda _: transport)
    global_scope = sentry_sdk.get_global_scope()
    previous_client = global_scope.get_client()

    with sentry_sdk.isolation_scope():
        try:
            setup_telemetry(
                "test",
                "test",
                "https://key@example.invalid/1",
                lambda _: False,
                traces_sample_rate=1.0,
            )
            app = FastAPI()
            async with AsyncClient(transport=ASGITransport(app=app)) as client:
                # With no matching route, the span can also be named after the URL.
                await client.post(WEBHOOK_URL)
            logging.getLogger(__name__).error("test error event")
        finally:
            client = sentry_sdk.get_client()
            global_scope.set_client(previous_client)
            if client is not previous_client:
                client.close()

    items = [
        item
        for call in transport.capture_envelope.call_args_list
        for item in call.args[0].items
    ]
    assert any(
        item.type == "event" and b"test error event" in item.get_bytes()
        for item in items
    )
    span_payloads = [item.get_bytes() for item in items if item.type == "span"]
    assert any(b"/webhooks/tcloud/[Filtered]" in payload for payload in span_payloads)
    for payload in span_payloads:
        assert TOKEN.encode() not in payload
