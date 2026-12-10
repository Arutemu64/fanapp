import json
from typing import Any, override

import httpx2
import pytest
from dishka import AsyncContainer
from pydantic import SecretStr
from sqlalchemy.ext.asyncio import AsyncSession

from fanfan.adapters.db.gateways.social_identity import SocialIdentityGateway
from fanfan.adapters.db.uow import UnitOfWork
from fanfan.adapters.tgbot.client import TelegramApiClient, TelegramApiError
from fanfan.adapters.tgbot.config import TelegramConfig
from fanfan.adapters.tgbot.notifier import TelegramNotifier, TelegramRateLimiter
from fanfan.application.dto.social_identity import SocialIdentityDTO
from fanfan.core.exceptions.notifications import (
    NotificationChannelUnavailable,
    NotificationRetryAfter,
    UserNotReachable,
    UserRevokedChannel,
)
from fanfan.core.models.notification import Notification
from fanfan.core.models.user import User
from fanfan.core.vo.notification import NotificationType, generate_notification_id
from fanfan.core.vo.social_identity import SocialProvider, generate_social_identity_id
from fanfan.core.vo.user import UserId
from fanfan.presentation.web.config import WebConfig

pytestmark = [pytest.mark.asyncio, pytest.mark.integration]

TG_USER_ID = 777


def _notification(
    user_id: UserId, *, title: str = "Внимание", path: str | None = "/schedule"
) -> Notification:
    return Notification(
        id=generate_notification_id(),
        user_id=user_id,
        title=title,
        body="Тело <b>уведомления</b>",
        type=NotificationType.DEFAULT,
        path=path,
        mailing_id=None,
        seen_at=None,
    )


def _identity(user: User) -> SocialIdentityDTO:
    return SocialIdentityDTO(
        id=generate_social_identity_id(),
        user_id=user.id,
        provider=SocialProvider.TELEGRAM,
        subject=str(TG_USER_ID),
        provider_user_id=TG_USER_ID,
    )


def _web_config() -> WebConfig:
    return WebConfig(
        host="localhost",
        port=8000,
        public_url="https://app.example",
        secret_key="secret",
    )


class _RecordingClient(TelegramApiClient):
    """Records each send and optionally raises. Skips `super().__init__()`: the
    override replaces the only method that would use the HTTP client."""

    def __init__(self, *, error: Exception | None = None) -> None:
        self._error = error
        self.session: AsyncSession | None = None
        self.transaction_at_send: bool | None = None
        self.calls: list[dict[str, Any]] = []

    @override
    async def send_message(
        self, *, chat_id: int, text: str, reply_markup: dict[str, Any]
    ) -> None:
        if self.session is not None:
            self.transaction_at_send = self.session.in_transaction()
        self.calls.append(
            {"chat_id": chat_id, "text": text, "reply_markup": reply_markup}
        )
        if self._error is not None:
            raise self._error


async def _notifier(
    dishka_request: AsyncContainer,
    *,
    identity: SocialIdentityDTO | None,
    client: _RecordingClient,
) -> TelegramNotifier:
    identities = await dishka_request.get(SocialIdentityGateway)
    uow = await dishka_request.get(UnitOfWork)
    if identity is not None:
        await identities.add(
            user_id=identity.user_id,
            provider=identity.provider,
            subject=identity.subject,
            provider_user_id=identity.provider_user_id,
        )
        await uow.commit()
    return TelegramNotifier(
        client=client,
        social_identity_gateway=identities,
        uow=uow,
        rate_limiter=TelegramRateLimiter(),
        web_config=_web_config(),
    )


async def test_ends_lookup_transaction_before_sending(
    dishka_request: AsyncContainer, visitor: User
) -> None:
    client = _RecordingClient()
    client.session = await dishka_request.get(AsyncSession)
    notifier = await _notifier(
        dishka_request, identity=_identity(visitor), client=client
    )

    await notifier.send_notification(_notification(visitor.id))

    assert client.transaction_at_send is False
    assert len(client.calls) == 1


async def test_sends_html_with_escaped_title_and_deep_link_button(
    dishka_request: AsyncContainer, visitor: User
) -> None:
    client = _RecordingClient()
    notifier = await _notifier(
        dishka_request, identity=_identity(visitor), client=client
    )

    await notifier.send_notification(_notification(visitor.id, title="Кафе A&B"))

    assert len(client.calls) == 1
    call = client.calls[0]
    assert call["chat_id"] == TG_USER_ID
    assert "КАФЕ A&amp;B" in call["text"]
    assert "Тело <b>уведомления</b>" in call["text"]
    button = call["reply_markup"]["inline_keyboard"][0][0]
    assert button == {
        "text": "📅 Открыть программу",
        "url": "https://app.example/schedule",
        "style": "primary",
    }


async def test_button_without_a_known_path_opens_the_app(
    dishka_request: AsyncContainer, visitor: User
) -> None:
    client = _RecordingClient()
    notifier = await _notifier(
        dishka_request, identity=_identity(visitor), client=client
    )

    await notifier.send_notification(_notification(visitor.id, path=None))

    button = client.calls[0]["reply_markup"]["inline_keyboard"][0][0]
    assert button["text"] == "🌐 Открыть приложение"
    assert button["url"] == "https://app.example/"


async def test_unlinked_user_is_unreachable(
    dishka_request: AsyncContainer, visitor: User
) -> None:
    client = _RecordingClient()
    notifier = await _notifier(dishka_request, identity=None, client=client)

    with pytest.raises(UserNotReachable):
        await notifier.send_notification(_notification(visitor.id))
    assert client.calls == []


async def test_retry_after_maps_to_notification_retry_after(
    dishka_request: AsyncContainer, visitor: User
) -> None:
    error = TelegramApiError(
        status=429, description="Too Many Requests: retry after 9", retry_after=9
    )
    notifier = await _notifier(
        dishka_request,
        identity=_identity(visitor),
        client=_RecordingClient(error=error),
    )

    with pytest.raises(NotificationRetryAfter) as exc:
        await notifier.send_notification(_notification(visitor.id))
    assert exc.value.retry_after == 9


async def test_a_blocked_bot_revokes_telegram(
    dishka_request: AsyncContainer, visitor: User
) -> None:
    error = TelegramApiError(
        status=403, description="Forbidden: bot was blocked by the user"
    )
    notifier = await _notifier(
        dishka_request,
        identity=_identity(visitor),
        client=_RecordingClient(error=error),
    )

    with pytest.raises(UserRevokedChannel):
        await notifier.send_notification(_notification(visitor.id))


async def test_bad_request_is_unreachable(
    dishka_request: AsyncContainer, visitor: User
) -> None:
    error = TelegramApiError(
        status=400, description="Bad Request: can't parse entities"
    )
    notifier = await _notifier(
        dishka_request,
        identity=_identity(visitor),
        client=_RecordingClient(error=error),
    )

    with pytest.raises(UserNotReachable):
        await notifier.send_notification(_notification(visitor.id))


async def test_unauthorized_token_is_channel_unavailable(
    dishka_request: AsyncContainer, visitor: User
) -> None:
    error = TelegramApiError(status=401, description="Unauthorized")
    notifier = await _notifier(
        dishka_request,
        identity=_identity(visitor),
        client=_RecordingClient(error=error),
    )

    with pytest.raises(NotificationChannelUnavailable):
        await notifier.send_notification(_notification(visitor.id))


@pytest.mark.parametrize(
    "error",
    [
        pytest.param(
            TelegramApiError(status=502, description="Bad Gateway"), id="server_error"
        ),
        pytest.param(
            TelegramApiError(status=429, description="Too Many Requests"),
            id="rate_limited_without_retry_after",
        ),
    ],
)
async def test_transient_errors_propagate_for_redelivery(
    dishka_request: AsyncContainer,
    visitor: User,
    error: TelegramApiError,
) -> None:
    notifier = await _notifier(
        dishka_request,
        identity=_identity(visitor),
        client=_RecordingClient(error=error),
    )

    with pytest.raises(TelegramApiError):
        await notifier.send_notification(_notification(visitor.id))


def _api_client(handler: httpx2.MockTransport) -> TelegramApiClient:
    return TelegramApiClient(
        client=httpx2.AsyncClient(transport=handler),
        config=TelegramConfig(
            token=SecretStr("123:abc"), client_id="id", client_secret=SecretStr("s")
        ),
    )


async def test_client_posts_json_to_the_token_path() -> None:
    seen: list[httpx2.Request] = []

    def handler(request: httpx2.Request) -> httpx2.Response:
        seen.append(request)
        return httpx2.Response(200, json={"ok": True, "result": {}})

    client = _api_client(httpx2.MockTransport(handler))
    await client.send_message(
        chat_id=7, text="hi", reply_markup={"inline_keyboard": []}
    )

    assert str(seen[0].url) == "https://api.telegram.org/bot123:abc/sendMessage"
    assert json.loads(seen[0].content) == {
        "chat_id": 7,
        "text": "hi",
        "parse_mode": "HTML",
        "link_preview_options": {"is_disabled": True},
        "reply_markup": {"inline_keyboard": []},
    }


async def test_client_reads_retry_after_from_a_429_body() -> None:
    body = {
        "ok": False,
        "error_code": 429,
        "description": "Too Many Requests: retry after 17",
        "parameters": {"retry_after": 17},
    }
    client = _api_client(
        httpx2.MockTransport(lambda _: httpx2.Response(429, json=body))
    )

    with pytest.raises(TelegramApiError) as exc:
        await client.send_message(chat_id=7, text="hi", reply_markup={})
    assert exc.value.status == 429
    assert exc.value.retry_after == 17


async def test_client_classifies_a_non_json_error_by_status() -> None:
    client = _api_client(
        httpx2.MockTransport(lambda _: httpx2.Response(502, text="<html>Bad Gateway"))
    )

    with pytest.raises(TelegramApiError) as exc:
        await client.send_message(chat_id=7, text="hi", reply_markup={})
    assert exc.value.status == 502
    assert exc.value.retry_after is None
