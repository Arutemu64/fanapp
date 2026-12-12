import pytest
from dishka import make_async_container
from starlette.testclient import TestClient

from fanfan.presentation.web.factory import build_app
from tests.fixtures import config

pytestmark = pytest.mark.unit
LIMIT = 10 * 1024 * 1024


def _client() -> TestClient:
    app = build_app(
        make_async_container(), config.TestConfigProvider().get_web_config()
    )

    return TestClient(app)


def test_accepts_body_at_limit() -> None:
    with _client() as client:
        response = client.post(
            "/webhooks/festengine", content=b"{}" + b" " * (LIMIT - 2)
        )
    assert response.status_code == 422  # Reached payload validation.


@pytest.mark.parametrize("chunked", [True, False])
def test_rejects_oversized_body(*, chunked: bool) -> None:
    body = b"{}" + b" " * (LIMIT - 2)
    with _client() as client:
        response = client.post(
            "/webhooks/festengine",
            content=iter([body, b"x"]) if chunked else body + b"x",
        )
    assert response.status_code == 413
    assert response.json()["code"] == "HTTP_ERROR"
    assert response.headers["content-type"] == "application/problem+json"
