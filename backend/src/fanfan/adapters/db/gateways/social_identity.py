from sqlalchemy import and_, delete, func, select
from sqlalchemy.ext.asyncio import AsyncSession

from fanfan.adapters.db.constraints import translate_integrity_error
from fanfan.adapters.db.models import SocialIdentityORM
from fanfan.application.dto.social_identity import SocialIdentityDTO
from fanfan.core.exceptions.users import (
    SocialAccountLinkedToAnotherUser,
    UserAlreadyHasProviderLinked,
)
from fanfan.core.vo.social_identity import (
    SocialIdentityId,
    SocialProvider,
    generate_social_identity_id,
)
from fanfan.core.vo.user import UserId


def _parse_dto(orm: SocialIdentityORM) -> SocialIdentityDTO:
    return SocialIdentityDTO(
        id=SocialIdentityId(orm.id),
        user_id=UserId(orm.user_id),
        provider=orm.provider,
        subject=orm.subject,
        provider_user_id=orm.provider_user_id,
    )


class SocialIdentityGateway:
    def __init__(self, session: AsyncSession) -> None:
        self.session = session

    async def add(
        self,
        *,
        user_id: UserId,
        provider: SocialProvider,
        subject: str,
        provider_user_id: int,
    ) -> None:
        with translate_integrity_error(
            {
                "uq_social_identities_provider": SocialAccountLinkedToAnotherUser,
                "uq_social_identities_user_id": UserAlreadyHasProviderLinked,
            }
        ):
            self.session.add(
                SocialIdentityORM(
                    id=generate_social_identity_id(),
                    user_id=user_id,
                    provider=provider,
                    subject=subject,
                    provider_user_id=provider_user_id,
                )
            )
            await self.session.flush()

    async def get_by_provider(
        self, user_id: UserId, provider: SocialProvider
    ) -> SocialIdentityDTO | None:
        stmt = (
            select(SocialIdentityORM)
            .where(
                and_(
                    SocialIdentityORM.user_id == user_id,
                    SocialIdentityORM.provider == provider,
                )
            )
            .with_for_update()
        )
        social_identity_orm = await self.session.scalar(stmt)
        return _parse_dto(social_identity_orm) if social_identity_orm else None

    async def get_by_subject(
        self, provider: SocialProvider, subject: str
    ) -> SocialIdentityDTO | None:
        stmt = (
            select(SocialIdentityORM)
            .where(
                and_(
                    SocialIdentityORM.provider == provider,
                    SocialIdentityORM.subject == subject,
                )
            )
            .with_for_update()
        )
        social_identity_orm = await self.session.scalar(stmt)
        return _parse_dto(social_identity_orm) if social_identity_orm else None

    async def count_by_user(self, user_id: UserId) -> int:
        stmt = (
            select(func.count())
            .select_from(SocialIdentityORM)
            .where(SocialIdentityORM.user_id == user_id)
        )
        return await self.session.scalar(stmt) or 0

    async def delete(self, identity_id: SocialIdentityId) -> None:
        await self.session.execute(
            delete(SocialIdentityORM).where(SocialIdentityORM.id == identity_id)
        )
        await self.session.flush()
