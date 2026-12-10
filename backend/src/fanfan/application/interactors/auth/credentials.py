from pydantic import BaseModel, EmailStr, Field

from fanfan.adapters.auth.password_hasher import PasswordHasher
from fanfan.adapters.db.expiring.cooldown import Cooldown
from fanfan.adapters.db.expiring.session_store import SessionStore
from fanfan.adapters.db.expiring.token_registry import TokenRegistry
from fanfan.adapters.db.gateways.users import UserGateway
from fanfan.adapters.db.uow import UnitOfWork
from fanfan.adapters.jinja.renderer import TemplateRenderer
from fanfan.application.dto.input import InputModel
from fanfan.application.ports.email_sender import (
    EmailMessage,
    EmailRecipient,
    EmailSender,
)
from fanfan.application.services.current_user import CurrentUserProvider
from fanfan.core.exceptions.auth import IncorrectPassword, InvalidOtpCode
from fanfan.core.exceptions.rate_limit import CooldownActive, EmailCodeRequestTooFast
from fanfan.core.exceptions.users import EmailAlreadyExists, UserNotFound
from fanfan.core.services.email_login import (
    EMAIL_CODE_REQUEST_COOLDOWN_SECONDS,
    EMAIL_CONFIRMATION_CODE_MAX_AGE_SECONDS,
    EMAIL_OTP_LOCKOUT_SECONDS,
    EMAIL_OTP_MAX_ATTEMPTS,
    generate_numeric_code,
)
from fanfan.core.vo.email import Email
from fanfan.core.vo.fields import PASSWORD_FIELD, PASSWORD_MAX_LENGTH
from fanfan.core.vo.user import UserId


class ChangePasswordInput(InputModel):
    old_password: str | None = Field(max_length=PASSWORD_MAX_LENGTH, repr=False)
    new_password: str = PASSWORD_FIELD


class ChangePassword:
    def __init__(
        self,
        password_hasher: PasswordHasher,
        user_gateway: UserGateway,
        current_user_provider: CurrentUserProvider,
        session_store: SessionStore,
        uow: UnitOfWork,
    ) -> None:
        self.password_hasher = password_hasher
        self.user_gateway = user_gateway
        self.current_user_provider = current_user_provider
        self.session_store = session_store
        self.uow = uow

    async def __call__(
        self,
        data: ChangePasswordInput,
    ) -> str:
        current_user = await self.current_user_provider.require_user(lock=True)
        if current_user.hashed_password:
            if data.old_password:
                if not await self.password_hasher.verify(
                    data.old_password, current_user.hashed_password
                ):
                    raise IncorrectPassword
            else:
                raise IncorrectPassword
        new_password_hash = await self.password_hasher.hash(data.new_password)
        current_user.set_password_hash(new_password_hash)
        await self.user_gateway.save(current_user)
        await self.uow.commit()

        await self.session_store.revoke_user_sessions(current_user.id)
        return await self.session_store.create_session(current_user.id)


class SendEmailConfirmationCodeInput(BaseModel):
    user_id: UserId
    target_email: str


class SendEmailConfirmationCode:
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

    async def __call__(self, data: SendEmailConfirmationCodeInput) -> None:
        user = await self.user_gateway.get_by_id(data.user_id)
        if user is None:
            raise UserNotFound

        code = generate_numeric_code()
        await self.token_registry.issue_email_confirmation_code(
            user_id=user.id,
            email=data.target_email,
            code=code,
            ttl_seconds=EMAIL_CONFIRMATION_CODE_MAX_AGE_SECONDS,
        )

        template_context = {
            "username": user.username,
            "confirmation_code": code,
            "expires_in_minutes": max(1, EMAIL_CONFIRMATION_CODE_MAX_AGE_SECONDS // 60),
        }
        html_body = await self.template_renderer.render(
            "email_confirmation_code.jinja2", template_context
        )
        text_body = await self.template_renderer.render(
            "email_confirmation_code.txt.jinja2", template_context
        )
        message = EmailMessage(
            subject=f"{code} — подтвердите почту в ФАН ФАН",
            recipients=[
                EmailRecipient(
                    name=user.username or "Пользователь",
                    email=data.target_email,
                )
            ],
            html_body=html_body,
            text_body=text_body,
        )
        await self.email_sender.send(message)


class ChangeEmailInput(InputModel):
    new_email: EmailStr


class ChangeEmail:
    def __init__(
        self,
        user_gateway: UserGateway,
        current_user_provider: CurrentUserProvider,
        send_email_confirmation_code: SendEmailConfirmationCode,
        cooldown: Cooldown,
    ) -> None:
        self.user_gateway = user_gateway
        self.current_user_provider = current_user_provider
        self.send_email_confirmation_code = send_email_confirmation_code
        self.cooldown = cooldown

    async def __call__(self, data: ChangeEmailInput) -> None:
        new_email = Email(data.new_email)
        current_user = await self.current_user_provider.require_user()

        if current_user.email == new_email:
            return

        existing_user = await self.user_gateway.get_by_email(new_email.value)
        if existing_user is not None and existing_user.id != current_user.id:
            raise EmailAlreadyExists

        claim = self.cooldown.claim(
            f"email_code_request:{new_email.value}", EMAIL_CODE_REQUEST_COOLDOWN_SECONDS
        )
        try:
            async with claim:
                await self.send_email_confirmation_code(
                    SendEmailConfirmationCodeInput(
                        user_id=current_user.id,
                        target_email=new_email.value,
                    )
                )
        except CooldownActive as e:
            raise EmailCodeRequestTooFast(retry_after=e.details["retry_after"]) from e


class ConfirmEmailCodeInput(InputModel):
    code: str = Field(min_length=6, max_length=6, pattern=r"^\d{6}$", repr=False)


class ConfirmEmailCode:
    def __init__(
        self,
        user_gateway: UserGateway,
        current_user_provider: CurrentUserProvider,
        token_registry: TokenRegistry,
        uow: UnitOfWork,
    ) -> None:
        self.user_gateway = user_gateway
        self.current_user_provider = current_user_provider
        self.token_registry = token_registry
        self.uow = uow

    async def __call__(self, data: ConfirmEmailCodeInput) -> None:
        current_user = await self.current_user_provider.require_user(lock=True)

        target_email_value = await self.token_registry.consume_email_confirmation_code(
            user_id=current_user.id,
            code=data.code,
            max_attempts=EMAIL_OTP_MAX_ATTEMPTS,
            window_seconds=EMAIL_OTP_LOCKOUT_SECONDS,
        )
        if target_email_value is None:
            raise InvalidOtpCode

        target_email = Email(target_email_value)

        existing_user = await self.user_gateway.get_by_email(target_email.value)
        if existing_user is not None and existing_user.id != current_user.id:
            raise InvalidOtpCode

        current_user.set_email(target_email)
        try:
            await self.user_gateway.save(current_user)
            await self.uow.commit()
        except EmailAlreadyExists as e:
            raise InvalidOtpCode from e
