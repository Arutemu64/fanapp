import json
import logging
from typing import Any, override
from urllib.parse import parse_qs

import httpx2
import pytest
from dishka import AsyncContainer
from sqlalchemy.ext.asyncio import AsyncSession

from fanfan.adapters.db.gateways.social_identity import SocialIdentityGateway
from fanfan.adapters.db.uow import UnitOfWork
from fanfan.adapters.vk.client import VkApiClient, VkApiError
from fanfan.adapters.vk.config import VkConfig
from fanfan.adapters.vk.notifier import VkNotifier
from fanfan.application.dto.social_identity import SocialIdentityDTO
from fanfan.core.exceptions.notifications import (
    NotificationChannelUnavailable,
    NotificationRetryAfter,
    UserNotReachable,
    UserRevokedChannel,
)
from fanfan.core.models.notification import Notification
from fanfan.core.models.user import User
from fanfan.core.vo.notification import (
    NotificationType,
    generate_notification_id,
)
from fanfan.core.vo.social_identity import (
    SocialProvider,
    generate_social_identity_id,
)
from fanfan.core.vo.user import UserId
from fanfan.presentation.web.config import WebConfig

VK_USER_ID = 555
VK_GROUP_ID = 777

_KEYBOARD: dict[str, Any] = {"inline": True, "buttons": []}


def _make_notification(
    user_id: UserId, *, body: str = "Тело <b>уведомления</b>"
) -> Notification:
    return Notification(
        id=generate_notification_id(),
        user_id=user_id,
        title="Внимание",
        body=body,
        type=NotificationType.DEFAULT,
        path="/schedule",
        mailing_id=None,
        seen_at=None,
    )


def _vk_config() -> VkConfig:
    return VkConfig(
        client_id="app",
        client_secret="app-secret",
        group_token="group-token",
        group_id=VK_GROUP_ID,
    )


def _web_config() -> WebConfig:
    return WebConfig(
        host="localhost",
        port=8000,
        public_url="https://app.example",
        secret_key="secret",
    )


def _identity_for(user: User) -> SocialIdentityDTO:
    return SocialIdentityDTO(
        id=generate_social_identity_id(),
        user_id=user.id,
        provider=SocialProvider.VK,
        subject=str(VK_USER_ID),
        provider_user_id=VK_USER_ID,
    )


class _VkTransport:
    """MockTransport handler standing in for the VK messages.send endpoint.

    VK answers with HTTP 200 and either a ``response`` or an ``error`` object;
    this replays a chosen error code (or a success) and records each request so
    tests can assert on the posted form body.
    """

    def __init__(self, *, error_code: int | None = None, response: object = 1) -> None:
        self._error_code = error_code
        self._response = response
        self.requests: list[httpx2.Request] = []

    def __call__(self, request: httpx2.Request) -> httpx2.Response:
        self.requests.append(request)
        if self._error_code is not None:
            body: dict[str, Any] = {
                "error": {"error_code": self._error_code, "error_msg": "boom"}
            }
        else:
            body = {"response": self._response}
        return httpx2.Response(200, json=body)

    def form_body(self, index: int = 0) -> dict[str, str]:
        content = self.requests[index].content.decode()
        return {key: values[0] for key, values in parse_qs(content).items()}


def _api_client(transport: _VkTransport) -> VkApiClient:
    http = httpx2.AsyncClient(transport=httpx2.MockTransport(transport))
    return VkApiClient(client=http, config=_vk_config())


async def test_client_posts_token_version_and_message() -> None:
    transport = _VkTransport()
    client = _api_client(transport)

    message_id = await client.send_message(
        peer_id=VK_USER_ID, message="привет", random_id=7, keyboard=_KEYBOARD
    )

    assert message_id == 1
    sent = transport.form_body()
    assert sent["peer_id"] == str(VK_USER_ID)
    assert sent["message"] == "привет"
    assert sent["access_token"] == "group-token"
    assert sent["v"] == "5.199"
    assert sent["random_id"] == "7"
    assert json.loads(sent["keyboard"]) == _KEYBOARD
    assert sent["dont_parse_links"] == "1"


async def test_client_asks_whether_the_group_may_message_a_user() -> None:
    transport = _VkTransport(response={"is_allowed": 1})
    client = _api_client(transport)

    allowed = await client.is_messages_from_group_allowed(user_id=VK_USER_ID)

    assert allowed is True
    sent = transport.form_body()
    assert transport.requests[0].url.path.endswith("isMessagesFromGroupAllowed")
    assert sent["group_id"] == str(VK_GROUP_ID)
    assert sent["user_id"] == str(VK_USER_ID)


async def test_client_deletes_message_only_on_group_side() -> None:
    transport = _VkTransport()
    client = _api_client(transport)

    await client.delete_message(message_id=42)

    sent = transport.form_body()
    assert sent["message_ids"] == "42"
    assert sent["delete_for_all"] == "0"
    assert sent["access_token"] == "group-token"
    assert sent["v"] == "5.199"


async def test_client_raises_vk_api_error_on_error_object() -> None:
    client = _api_client(_VkTransport(error_code=901))

    with pytest.raises(VkApiError) as exc:
        await client.send_message(
            peer_id=VK_USER_ID, message="hi", random_id=1, keyboard=_KEYBOARD
        )
    assert exc.value.code == 901


_SENT_MESSAGE_ID = 42


class _StubVkClient(VkApiClient):
    """Stands in for VkApiClient, recording sends/deletes and optionally raising.

    Subclasses the real client so `ty` verifies the overrides against the
    signatures the notifier calls. `__init__` does not call super(): there is no
    httpx pool or VK token here, and both overridden methods replace every use.
    """

    def __init__(
        self,
        error: VkApiError | None = None,
        *,
        delete_error: Exception | None = None,
    ) -> None:
        self._error = error
        self._delete_error = delete_error
        self.session: AsyncSession | None = None
        self.transaction_at_send: bool | None = None
        self.calls: list[dict[str, Any]] = []
        self.deleted: list[int] = []

    @override
    async def send_message(
        self,
        *,
        peer_id: int,
        message: str,
        random_id: int,
        keyboard: dict[str, Any],
    ) -> int:
        if self.session is not None:
            self.transaction_at_send = self.session.in_transaction()
        self.calls.append(
            {
                "peer_id": peer_id,
                "message": message,
                "random_id": random_id,
                "keyboard": keyboard,
            }
        )
        if self._error is not None:
            raise self._error
        return _SENT_MESSAGE_ID

    @override
    async def delete_message(self, *, message_id: int) -> None:
        self.deleted.append(message_id)
        if self._delete_error is not None:
            raise self._delete_error


async def _notifier(
    dishka_request: AsyncContainer,
    *,
    identity: SocialIdentityDTO | None,
    client: _StubVkClient,
) -> VkNotifier:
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
    return VkNotifier(
        client=client,
        social_identity_gateway=identities,
        uow=uow,
        web_config=_web_config(),
    )


async def test_ends_lookup_transaction_before_sending(
    dishka_request: AsyncContainer, visitor: User
) -> None:
    client = _StubVkClient()
    client.session = await dishka_request.get(AsyncSession)
    notifier = await _notifier(
        dishka_request, identity=_identity_for(visitor), client=client
    )

    await notifier.send_notification(_make_notification(visitor.id))

    assert client.transaction_at_send is False
    assert len(client.calls) == 1


async def test_sends_plain_text_to_linked_user(
    dishka_request: AsyncContainer, visitor: User
) -> None:
    client = _StubVkClient()
    notifier = await _notifier(
        dishka_request, identity=_identity_for(visitor), client=client
    )

    await notifier.send_notification(_make_notification(visitor.id))

    assert len(client.calls) == 1
    sent = client.calls[0]
    assert sent["peer_id"] == VK_USER_ID
    assert "<b>" not in sent["message"]
    assert "уведомления" in sent["message"]
    assert "https://app.example/schedule" not in sent["message"]
    assert client.deleted == [_SENT_MESSAGE_ID]


async def test_attaches_a_link_button_named_after_the_destination(
    dishka_request: AsyncContainer, visitor: User
) -> None:
    client = _StubVkClient()
    notifier = await _notifier(
        dishka_request, identity=_identity_for(visitor), client=client
    )

    await notifier.send_notification(_make_notification(visitor.id))

    assert client.calls[0]["keyboard"] == {
        "inline": True,
        "buttons": [
            [
                {
                    "action": {
                        "type": "open_link",
                        "link": "https://app.example/schedule",
                        "label": "📅 Открыть программу",
                    }
                }
            ]
        ],
    }


@pytest.mark.parametrize(
    ("body", "expected"),
    [
        pytest.param(
            'Подробнее <a href="https://fan.example/a?x=1&amp;y=2">тут</a>',
            "Подробнее тут (https://fan.example/a?x=1&y=2)",
            id="named_link",
        ),
        pytest.param(
            '<a href="https://fan.example">https://fan.example</a>',
            "https://fan.example",
            id="bare_link",
        ),
    ],
)
async def test_keeps_link_targets_in_plain_text(
    dishka_request: AsyncContainer, visitor: User, body: str, expected: str
) -> None:
    client = _StubVkClient()
    notifier = await _notifier(
        dishka_request, identity=_identity_for(visitor), client=client
    )

    await notifier.send_notification(_make_notification(visitor.id, body=body))

    assert expected in client.calls[0]["message"]


@pytest.mark.parametrize("code", [911, 912])
async def test_keyboard_refusals_are_channel_unavailable(
    dishka_request: AsyncContainer, visitor: User, code: int
) -> None:
    client = _StubVkClient(VkApiError(code=code, message="bot features off"))
    notifier = await _notifier(
        dishka_request, identity=_identity_for(visitor), client=client
    )

    with pytest.raises(NotificationChannelUnavailable):
        await notifier.send_notification(_make_notification(visitor.id))


@pytest.mark.parametrize(
    ("code", "cause", "other_cause"),
    [(911, "malformed", "bot features"), (912, "bot features", "malformed")],
)
async def test_keyboard_refusal_logs_the_fix_for_its_cause(
    dishka_request: AsyncContainer,
    visitor: User,
    *,
    code: int,
    cause: str,
    other_cause: str,
    caplog: pytest.LogCaptureFixture,
    monkeypatch: pytest.MonkeyPatch,
) -> None:
    # Alembic's fileConfig in the migration tests disables existing loggers.
    monkeypatch.setattr(logging.getLogger(VkNotifier.__module__), "disabled", False)
    client = _StubVkClient(VkApiError(code=code, message="refused"))
    notifier = await _notifier(
        dishka_request, identity=_identity_for(visitor), client=client
    )

    with pytest.raises(NotificationChannelUnavailable):
        await notifier.send_notification(_make_notification(visitor.id))
    assert cause in caplog.text
    assert other_cause not in caplog.text


async def test_delete_failure_does_not_fail_delivery(
    dishka_request: AsyncContainer, visitor: User
) -> None:
    client = _StubVkClient(delete_error=VkApiError(code=100500, message="boom"))
    notifier = await _notifier(
        dishka_request, identity=_identity_for(visitor), client=client
    )

    await notifier.send_notification(_make_notification(visitor.id))

    assert len(client.calls) == 1
    assert client.deleted == [_SENT_MESSAGE_ID]


async def test_delete_skipped_when_send_fails(
    dishka_request: AsyncContainer, visitor: User
) -> None:
    client = _StubVkClient(VkApiError(code=901, message="not allowed"))
    notifier = await _notifier(
        dishka_request, identity=_identity_for(visitor), client=client
    )

    with pytest.raises(UserNotReachable):
        await notifier.send_notification(_make_notification(visitor.id))
    assert client.deleted == []


async def test_unlinked_user_is_unreachable(
    dishka_request: AsyncContainer, visitor: User
) -> None:
    client = _StubVkClient()
    notifier = await _notifier(dishka_request, identity=None, client=client)

    with pytest.raises(UserNotReachable):
        await notifier.send_notification(_make_notification(visitor.id))
    assert client.calls == []


async def test_messages_not_allowed_is_unreachable(
    dishka_request: AsyncContainer, visitor: User
) -> None:
    client = _StubVkClient(VkApiError(code=901, message="not allowed"))
    notifier = await _notifier(
        dishka_request, identity=_identity_for(visitor), client=client
    )

    with pytest.raises(UserNotReachable):
        await notifier.send_notification(_make_notification(visitor.id))


@pytest.mark.parametrize("code", [900, 901, 902])
async def test_codes_where_the_user_shut_the_community_out_revoke_vk(
    dishka_request: AsyncContainer,
    visitor: User,
    code: int,
) -> None:
    client = _StubVkClient(VkApiError(code=code, message="refused"))
    notifier = await _notifier(
        dishka_request, identity=_identity_for(visitor), client=client
    )

    with pytest.raises(UserRevokedChannel):
        await notifier.send_notification(_make_notification(visitor.id))


@pytest.mark.parametrize("code", [7, 15, 987, 988, 1021])
async def test_codes_refusing_this_user_are_unreachable(
    dishka_request: AsyncContainer, visitor: User, code: int
) -> None:
    client = _StubVkClient(VkApiError(code=code, message="refused"))
    notifier = await _notifier(
        dishka_request, identity=_identity_for(visitor), client=client
    )

    with pytest.raises(UserNotReachable):
        await notifier.send_notification(_make_notification(visitor.id))


async def test_redelivery_reuses_the_random_id_so_vk_drops_the_duplicate(
    dishka_request: AsyncContainer, visitor: User
) -> None:
    client = _StubVkClient()
    notifier = await _notifier(
        dishka_request, identity=_identity_for(visitor), client=client
    )
    notification = _make_notification(visitor.id)

    await notifier.send_notification(notification)
    await notifier.send_notification(notification)
    await notifier.send_notification(_make_notification(visitor.id))

    first, redelivered, other = (call["random_id"] for call in client.calls)
    assert first == redelivered
    assert first != other
    assert 0 < first < 2**31


async def test_flood_control_asks_to_retry(
    dishka_request: AsyncContainer, visitor: User
) -> None:
    client = _StubVkClient(VkApiError(code=6, message="too many requests"))
    notifier = await _notifier(
        dishka_request, identity=_identity_for(visitor), client=client
    )

    with pytest.raises(NotificationRetryAfter):
        await notifier.send_notification(_make_notification(visitor.id))


async def test_invalid_token_is_channel_unavailable(
    dishka_request: AsyncContainer, visitor: User
) -> None:
    client = _StubVkClient(VkApiError(code=5, message="auth failed"))
    notifier = await _notifier(
        dishka_request, identity=_identity_for(visitor), client=client
    )

    with pytest.raises(NotificationChannelUnavailable):
        await notifier.send_notification(_make_notification(visitor.id))


async def test_unknown_error_propagates(
    dishka_request: AsyncContainer, visitor: User
) -> None:
    client = _StubVkClient(VkApiError(code=100500, message="mystery"))
    notifier = await _notifier(
        dishka_request, identity=_identity_for(visitor), client=client
    )

    with pytest.raises(VkApiError):
        await notifier.send_notification(_make_notification(visitor.id))
