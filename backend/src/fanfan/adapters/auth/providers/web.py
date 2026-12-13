from typing import override

import sentry_sdk
from fastapi import Request

from fanfan.adapters.db.expiring.session_store import SessionStore
from fanfan.application.ports.id_provider import IdProvider
from fanfan.core.exceptions.base import AccessDenied
from fanfan.core.vo.user import UserId
from fanfan.presentation.web.routes.auth.cookies import SESSION_COOKIE_NAME


class WebIdProvider(IdProvider):
    def __init__(
        self,
        request: Request,
        session_store: SessionStore,
    ) -> None:
        self.request = request
        self.session_store = session_store

    @override
    async def get_current_user_id(self) -> UserId | None:
        session_id = self.request.cookies.get(SESSION_COOKIE_NAME)
        if session_id is None:
            sentry_sdk.set_user(None)
            return None

        resolution = await self.session_store.resolve_session(session_id)
        if resolution.touched:
            self.request.state.renew_session_id = session_id

        if resolution.user_id is not None:
            expected = self.request.headers.get("X-Expected-User-Id")
            if expected is not None and expected != str(resolution.user_id):
                raise AccessDenied
            sentry_sdk.set_user({"id": str(resolution.user_id)})
        else:
            sentry_sdk.set_user(None)

        return resolution.user_id
