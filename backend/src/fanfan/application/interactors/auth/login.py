import logging
from typing import ClassVar

from pydantic import BaseModel, EmailStr, Field

from fanfan.adapters.auth.password_hasher import PasswordHasher
from fanfan.adapters.db.expiring.cooldown import Cooldown
from fanfan.adapters.db.expiring.purger import ExpiredStateStore
from fanfan.adapters.db.expiring.rate_limiter import RateLimiter
from fanfan.adapters.db.expiring.session_store import SessionStore
from fanfan.adapters.db.expiring.token_registry import TokenRegistry
from fanfan.adapters.db.gateways.users import UserGateway
from fanfan.adapters.db.uow import UnitOfWork
from fanfan.adapters.jinja.renderer import TemplateRenderer
from fanfan.application.dto.captcha import CaptchaChallengeDTO
from fanfan.application.dto.input import InputModel
from fanfan.application.ports.captcha import CaptchaVerifier
from fanfan.application.ports.email_sender import (
    EmailMessage,
    EmailRecipient,
    EmailSender,
)
from fanfan.application.services.user import UserService
from fanfan.core.exceptions.auth import InvalidCredentials, InvalidOtpCode
from fanfan.core.exceptions.rate_limit import (
    CooldownActive,
    EmailCodeRequestTooFast,
    TooManyAttempts,
    TooManyLoginAttempts,
    TooManyLoginCodeRequests,
)
from fanfan.core.exceptions.users import UserAlreadyExists, UserHasNoEmail, UserNotFound
from fanfan.core.models.user import User
from fanfan.core.services.email_login import (
    EMAIL_CODE_REQUEST_COOLDOWN_SECONDS,
    EMAIL_LOGIN_CODE_MAX_AGE_SECONDS,
    EMAIL_OTP_LOCKOUT_SECONDS,
    EMAIL_OTP_MAX_ATTEMPTS,
    generate_numeric_code,
)
from fanfan.core.utils.email import normalize_email
from fanfan.core.vo.email import Email
from fanfan.core.vo.fields import PASSWORD_MAX_LENGTH
from fanfan.core.vo.user import UserId, UserRole, generate_user_id

logger = logging.getLogger(__name__)


LOGIN_EMAIL_MAX_ATTEMPTS = 5
LOGIN_IP_MAX_ATTEMPTS = 20
LOGIN_ATTEMPTS_WINDOW_SECONDS = 900


class AuthenticateUserInput(BaseModel):
    email: EmailStr
    password: str = Field(max_length=PASSWORD_MAX_LENGTH, repr=False)
    client_ip: str | None = None


class AuthenticateUser:
    _dummy_hash: ClassVar[str | None] = None

    def __init__(
        self,
        user_gateway: UserGateway,
        password_hasher: PasswordHasher,
        session_store: SessionStore,
        rate_limiter: RateLimiter,
    ) -> None:
        self.user_gateway = user_gateway
        self.password_hasher = password_hasher
        self.session_store = session_store
        self.rate_limiter = rate_limiter

    async def _get_dummy_hash(self) -> str:
        if AuthenticateUser._dummy_hash is None:
            AuthenticateUser._dummy_hash = await self.password_hasher.hash(
                "dummy_password"
            )
        return AuthenticateUser._dummy_hash

    async def __call__(self, data: AuthenticateUserInput) -> str:
        normalized_email = normalize_email(data.email)

        await self._register_attempt(normalized_email, data.client_ip)

        user = await self.user_gateway.get_by_email(normalized_email, lock=True)
        if user is None:
            await self.password_hasher.verify(
                data.password, await self._get_dummy_hash()
            )
            logger.warning(
                "Password login failed",
                extra={"reason": "user_not_found", "client_ip": data.client_ip},
            )
            raise InvalidCredentials
        if user.hashed_password is None:
            logger.warning(
                "Password login failed",
                extra={
                    "reason": "no_password_set",
                    "actor_id": str(user.id),
                    "client_ip": data.client_ip,
                },
            )
            raise InvalidCredentials
        if not await self.password_hasher.verify(data.password, user.hashed_password):
            logger.warning(
                "Password login failed",
                extra={
                    "reason": "invalid_password",
                    "actor_id": str(user.id),
                    "client_ip": data.client_ip,
                },
            )
            raise InvalidCredentials

        await self._reset_attempts(normalized_email, data.client_ip)
        logger.info(
            "User authenticated via password",
            extra={"actor_id": str(user.id), "client_ip": data.client_ip},
        )
        return await self.session_store.create_session(user.id)

    async def _register_attempt(self, email: str, client_ip: str | None) -> None:
        try:
            await self.rate_limiter.hit(
                f"login:email:{email}",
                limit=LOGIN_EMAIL_MAX_ATTEMPTS,
                window_seconds=LOGIN_ATTEMPTS_WINDOW_SECONDS,
            )
            if client_ip:
                await self.rate_limiter.hit(
                    f"login:ip:{client_ip}",
                    limit=LOGIN_IP_MAX_ATTEMPTS,
                    window_seconds=LOGIN_ATTEMPTS_WINDOW_SECONDS,
                )
        except TooManyAttempts as e:
            logger.warning(
                "Login blocked: too many attempts",
                extra={"client_ip": client_ip},
            )
            raise TooManyLoginAttempts(retry_after=e.details["retry_after"]) from e

    async def _reset_attempts(self, email: str, client_ip: str | None) -> None:
        await self.rate_limiter.reset(f"login:email:{email}")
        if client_ip:
            await self.rate_limiter.reset(f"login:ip:{client_ip}")


CAPTCHA_CHALLENGE_IP_MAX_REQUESTS = 60
CAPTCHA_CHALLENGE_IP_WINDOW_SECONDS = 600


class GetCaptchaChallengeInput(BaseModel):
    client_ip: str | None = None


class GetCaptchaChallenge:
    def __init__(
        self, captcha_verifier: CaptchaVerifier, rate_limiter: RateLimiter
    ) -> None:
        self.captcha_verifier = captcha_verifier
        self.rate_limiter = rate_limiter

    async def __call__(self, data: GetCaptchaChallengeInput) -> CaptchaChallengeDTO:
        if data.client_ip:
            await self._register_ip_attempt(data.client_ip)
        challenge = await self.captcha_verifier.issue_challenge()
        return CaptchaChallengeDTO(challenge=challenge)

    async def _register_ip_attempt(self, client_ip: str) -> None:
        try:
            await self.rate_limiter.hit(
                f"captcha_challenge:ip:{client_ip}",
                limit=CAPTCHA_CHALLENGE_IP_MAX_REQUESTS,
                window_seconds=CAPTCHA_CHALLENGE_IP_WINDOW_SECONDS,
            )
        except TooManyAttempts as e:
            logger.warning(
                "Captcha challenge blocked: too many requests",
                extra={"client_ip": client_ip},
            )
            raise TooManyLoginCodeRequests(retry_after=e.details["retry_after"]) from e


class SendLoginCodeEmailInput(BaseModel):
    user_id: UserId


class SendLoginCodeEmail:
    def __init__(
        self,
        user_gateway: UserGateway,
        email_sender: EmailSender,
        template_renderer: TemplateRenderer,
        token_registry: TokenRegistry,
    ) -> None:
        self.email_sender = email_sender
        self.template_renderer = template_renderer
        self.user_gateway = user_gateway
        self.token_registry = token_registry

    async def __call__(self, data: SendLoginCodeEmailInput) -> None:
        user = await self.user_gateway.get_by_id(data.user_id)
        if user is None:
            raise UserNotFound
        if user.email is None:
            raise UserHasNoEmail
        email_value = user.email.value

        code = generate_numeric_code()
        await self.token_registry.issue_email_login_code(
            user_id=user.id,
            email=email_value,
            code=code,
            ttl_seconds=EMAIL_LOGIN_CODE_MAX_AGE_SECONDS,
        )

        template_context = {
            "username": user.username,
            "login_code": code,
            "expires_in_minutes": max(1, EMAIL_LOGIN_CODE_MAX_AGE_SECONDS // 60),
        }
        html_body = await self.template_renderer.render(
            "email_login_code.jinja2", template_context
        )
        text_body = await self.template_renderer.render(
            "email_login_code.txt.jinja2", template_context
        )
        message = EmailMessage(
            subject=f"{code} — код входа в ФАН ФАН",
            recipients=[EmailRecipient(name=user.username or "", email=email_value)],
            html_body=html_body,
            text_body=text_body,
        )
        await self.email_sender.send(message)


LOGIN_CODE_IP_MAX_REQUESTS = 20
LOGIN_CODE_IP_WINDOW_SECONDS = 600


class RequestLoginCodeInput(BaseModel):
    email: EmailStr
    captcha_token: str | None = None
    client_ip: str | None = None


class RequestLoginCode:
    def __init__(
        self,
        user_gateway: UserGateway,
        send_login_code_email: SendLoginCodeEmail,
        uow: UnitOfWork,
        user_service: UserService,
        cooldown: Cooldown,
        rate_limiter: RateLimiter,
        captcha_verifier: CaptchaVerifier,
    ) -> None:
        self.user_gateway = user_gateway
        self.send_login_code_email = send_login_code_email
        self.uow = uow
        self.user_service = user_service
        self.cooldown = cooldown
        self.rate_limiter = rate_limiter
        self.captcha_verifier = captcha_verifier

    async def __call__(self, data: RequestLoginCodeInput) -> None:
        if data.client_ip:
            await self._register_ip_attempt(data.client_ip)

        await self.captcha_verifier.verify(data.captcha_token)

        email = Email(data.email)

        claim = self.cooldown.claim(
            f"email_code_request:{email.value}", EMAIL_CODE_REQUEST_COOLDOWN_SECONDS
        )
        try:
            async with claim:
                user = await self._get_or_create_user(email)
                await self.send_login_code_email(
                    SendLoginCodeEmailInput(user_id=user.id)
                )
        except CooldownActive as e:
            raise EmailCodeRequestTooFast(retry_after=e.details["retry_after"]) from e

    async def _get_or_create_user(self, email: Email) -> User:
        user = await self.user_gateway.get_by_email(email.value)
        if user is not None:
            return user
        for _ in range(3):
            user = await self._try_create_user(email)
            if user is not None:
                return user
        msg = "Could not provision user for login code"
        raise RuntimeError(msg)

    async def _try_create_user(self, email: Email) -> User | None:
        user = User.create(
            id=generate_user_id(),
            username=await self.user_service.generate_username(),
            email=email,
            hashed_password=None,
            role=UserRole.VISITOR,
        )
        try:
            await self.user_gateway.add(user)
            await self.uow.commit()
        except UserAlreadyExists:
            await self.uow.rollback()
            return await self.user_gateway.get_by_email(email.value)
        return user

    async def _register_ip_attempt(self, client_ip: str) -> None:
        try:
            await self.rate_limiter.hit(
                f"login_code:ip:{client_ip}",
                limit=LOGIN_CODE_IP_MAX_REQUESTS,
                window_seconds=LOGIN_CODE_IP_WINDOW_SECONDS,
            )
        except TooManyAttempts as e:
            logger.warning(
                "Login code request blocked: too many requests",
                extra={"client_ip": client_ip},
            )
            raise TooManyLoginCodeRequests(retry_after=e.details["retry_after"]) from e


class LoginWithCodeInput(InputModel):
    email: EmailStr
    code: str = Field(min_length=6, max_length=6, pattern=r"^\d{6}$", repr=False)


class LoginWithCode:
    def __init__(
        self,
        user_gateway: UserGateway,
        token_registry: TokenRegistry,
        uow: UnitOfWork,
        session_store: SessionStore,
    ) -> None:
        self.user_gateway = user_gateway
        self.token_registry = token_registry
        self.uow = uow
        self.session_store = session_store

    async def __call__(self, data: LoginWithCodeInput) -> str:
        target_email = Email(data.email)
        user_id = await self.token_registry.consume_email_login_code(
            email=target_email.value,
            code=data.code,
            max_attempts=EMAIL_OTP_MAX_ATTEMPTS,
            window_seconds=EMAIL_OTP_LOCKOUT_SECONDS,
        )
        if user_id is None:
            logger.warning("Email code login failed", extra={"reason": "invalid_code"})
            raise InvalidOtpCode

        # Keep the verified email stable until the session has been issued.
        user = await self.user_gateway.get_by_id(user_id, lock=True)
        if user is None:
            raise UserNotFound

        if user.email is None or user.email != target_email:
            logger.warning(
                "Email code login failed",
                extra={"reason": "email_mismatch", "actor_id": str(user.id)},
            )
            raise InvalidOtpCode

        logger.info(
            "User authenticated via email code",
            extra={"actor_id": str(user.id)},
        )
        return await self.session_store.create_session(user.id)


class LogoutUser:
    def __init__(self, session_store: SessionStore) -> None:
        self.session_store = session_store

    async def __call__(self, session_id: str | None) -> None:
        if session_id is None:
            return
        await self.session_store.delete_session(session_id)


class PurgeExpiredState:
    """Retention job: drop expired sessions, email codes, rate limits and
    cooldowns.
    """

    def __init__(self, purger: ExpiredStateStore) -> None:
        self.purger = purger

    async def __call__(self) -> None:
        deleted = await self.purger.purge_expired()
        logger.info("Purged expired auth state", extra={"row_count": deleted})
