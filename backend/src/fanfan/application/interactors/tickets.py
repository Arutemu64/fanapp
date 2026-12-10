import logging
from typing import Annotated

from pydantic import BaseModel, Field
from pydantic.types import UuidVersion

from fanfan.adapters.db.gateways.app_settings import AppSettingsGateway
from fanfan.adapters.db.gateways.tickets import TicketGateway
from fanfan.adapters.db.gateways.users import UserGateway
from fanfan.adapters.db.uow import UnitOfWork
from fanfan.application.dto.input import InputModel
from fanfan.application.dto.page import CursorPagination, cut_page
from fanfan.application.dto.sync import AvailableSyncSources
from fanfan.application.dto.ticket import (
    TCloudEventRoleDTO,
    TicketListFilter,
    TicketListItemDTO,
)
from fanfan.application.ports.sources.tickets import (
    RevokedExternalTicket,
    TicketsSource,
)
from fanfan.application.services.current_user import CurrentUserProvider
from fanfan.application.services.permissions import PermissionService
from fanfan.application.services.tickets import TicketService
from fanfan.application.services.tickets_import import TicketImportService
from fanfan.core.exceptions.tickets import TicketBatchAlreadyExists, TicketNotFound
from fanfan.core.models.ticket_batch import TicketBatch
from fanfan.core.vo.permission import Permission
from fanfan.core.vo.sync import SyncSource
from fanfan.core.vo.ticket import TicketBatchId, normalize_ticket_barcode
from fanfan.core.vo.user import UserRole

logger = logging.getLogger(__name__)


MIN_AMOUNT = 1
MAX_AMOUNT = 100


class GenerateTicketsInput(InputModel):
    batch_id: Annotated[
        TicketBatchId,
        UuidVersion(7),
        Field(description="UUIDv7 the client generates once per generate form."),
    ]
    role: UserRole
    amount: int = Field(ge=MIN_AMOUNT, le=MAX_AMOUNT)


class GenerateTicketsOutput(BaseModel):
    barcodes: list[str]


class GenerateTickets:
    def __init__(
        self,
        current_user_provider: CurrentUserProvider,
        ticket_gateway: TicketGateway,
        perm_service: PermissionService,
        uow: UnitOfWork,
    ) -> None:
        self.current_user_provider = current_user_provider
        self.ticket_gateway = ticket_gateway
        self.perm_service = perm_service
        self.uow = uow

    async def __call__(self, data: GenerateTicketsInput) -> GenerateTicketsOutput:
        current_user = await self.current_user_provider.require_user()
        await self.perm_service.ensure(
            user=current_user, permission=Permission.TICKETS_MANAGE
        )

        existing = await self.ticket_gateway.get_batch(data.batch_id)
        if existing is not None:
            if not existing.is_same_request(
                by_user_id=current_user.id, role=data.role, amount=data.amount
            ):
                raise TicketBatchAlreadyExists
            logger.info(
                "Ticket batch replayed",
                extra={
                    "batch_id": str(existing.id),
                    "actor_id": str(current_user.id),
                },
            )
            return GenerateTicketsOutput(barcodes=existing.barcodes)

        batch = TicketBatch.issue(
            batch_id=data.batch_id,
            role=data.role,
            amount=data.amount,
            issued_by_user_id=current_user.id,
        )
        await self.ticket_gateway.add_batch(batch)
        await self.uow.commit()

        logger.info(
            "Tickets generated",
            extra={
                "batch_id": str(batch.id),
                "actor_id": str(current_user.id),
                "role": data.role.value,
                "amount": data.amount,
            },
        )
        return GenerateTicketsOutput(barcodes=batch.barcodes)


class LinkTicketInput(InputModel):
    barcode: str = Field(max_length=128)


class LinkTicket:
    def __init__(
        self,
        ticket_gateway: TicketGateway,
        user_gateway: UserGateway,
        tickets_service: TicketService,
        uow: UnitOfWork,
        current_user_provider: CurrentUserProvider,
    ) -> None:
        self.ticket_gateway = ticket_gateway
        self.user_gateway = user_gateway
        self.tickets_service = tickets_service
        self.uow = uow
        self.current_user_provider = current_user_provider

    async def __call__(self, data: LinkTicketInput) -> None:
        current_user = await self.current_user_provider.require_user(lock=True)
        barcode = data.barcode.strip()
        ticket = await self.ticket_gateway.get_by_barcode(barcode=barcode)
        normalized = normalize_ticket_barcode(barcode)
        if ticket is None and normalized != barcode:
            ticket = await self.ticket_gateway.get_by_barcode(barcode=normalized)
        if ticket is None:
            raise TicketNotFound
        await self.tickets_service.link_ticket(ticket=ticket, user=current_user)
        await self.uow.commit()
        logger.info(
            "Ticket linked",
            extra={
                "ticket_id": str(ticket.id),
                "actor_id": str(current_user.id),
            },
        )


class ListTicketsInput(BaseModel):
    pagination: CursorPagination
    ticket_filter: TicketListFilter = TicketListFilter()


class ListTicketsOutput(BaseModel):
    tickets: list[TicketListItemDTO]
    total: int
    next_cursor: str | None


class ListTickets:
    """Newest-first list of every ticket, generated or imported, for organizers."""

    def __init__(
        self,
        ticket_gateway: TicketGateway,
        current_user_provider: CurrentUserProvider,
        perm_service: PermissionService,
    ) -> None:
        self.ticket_gateway = ticket_gateway
        self.current_user_provider = current_user_provider
        self.perm_service = perm_service

    async def __call__(self, data: ListTicketsInput) -> ListTicketsOutput:
        current_user = await self.current_user_provider.require_user()
        await self.perm_service.ensure(
            user=current_user, permission=Permission.TICKETS_MANAGE
        )

        rows = await self.ticket_gateway.read_tickets_page(
            pagination=data.pagination, ticket_filter=data.ticket_filter
        )
        tickets, next_cursor = cut_page(rows, data.pagination)
        total = await self.ticket_gateway.count_tickets(
            ticket_filter=data.ticket_filter
        )
        return ListTicketsOutput(tickets=tickets, total=total, next_cursor=next_cursor)


class ProcessTicketOrderInput(BaseModel):
    order_id: str


class ProcessTicketOrderOutput(BaseModel):
    new_tickets_count: int


class ProcessTicketOrder:
    def __init__(
        self,
        source: TicketsSource,
        app_settings_gateway: AppSettingsGateway,
        ticket_import_service: TicketImportService,
        uow: UnitOfWork,
    ) -> None:
        self.source = source
        self.app_settings_gateway = app_settings_gateway
        self.ticket_import_service = ticket_import_service
        self.uow = uow

    async def __call__(self, data: ProcessTicketOrderInput) -> ProcessTicketOrderOutput:
        tickets = await self.source.fetch_order_tickets(data.order_id)
        tickets_config = (await self.app_settings_gateway.get()).tickets
        new_tickets_count = 0
        for external in tickets:
            role = tickets_config.role_for_tcloud_event(external.event_id)
            if await self.ticket_import_service.import_ticket(external, role=role):
                new_tickets_count += 1
        await self.uow.commit()
        logger.info(
            "TicketsCloud order processed",
            extra={"order_id": data.order_id, "new_tickets": new_tickets_count},
        )
        return ProcessTicketOrderOutput(new_tickets_count=new_tickets_count)


COMMIT_BATCH_SIZE = 200


class SyncTicketsOutput(BaseModel):
    new_tickets_count: int
    revoked_tickets_count: int


class SyncTickets:
    def __init__(
        self,
        source: TicketsSource,
        app_settings_gateway: AppSettingsGateway,
        ticket_import_service: TicketImportService,
        uow: UnitOfWork,
    ) -> None:
        self.source = source
        self.app_settings_gateway = app_settings_gateway
        self.ticket_import_service = ticket_import_service
        self.uow = uow

    async def __call__(self) -> SyncTicketsOutput:
        tickets_config = (await self.app_settings_gateway.get()).tickets

        refunded = {revoked async for revoked in self.source.fetch_revoked_tickets()}

        new_tickets_count = 0
        revoked_tickets_count = 0
        seen_since_commit = 0
        async for external in self.source.fetch_all_tickets():
            sale = RevokedExternalTicket(
                order_id=external.order_id, external_id=external.external_id
            )
            is_refunded = sale in refunded
            imported = await self.ticket_import_service.import_ticket(
                external,
                role=tickets_config.role_for_tcloud_event(external.event_id),
                refunded=is_refunded,
            )
            if imported and is_refunded:
                revoked_tickets_count += 1
            elif imported:
                new_tickets_count += 1
            seen_since_commit += 1
            if seen_since_commit >= COMMIT_BATCH_SIZE:
                await self.uow.commit()
                seen_since_commit = 0
                logger.info(
                    "TicketsCloud sync progress",
                    extra={"new_tickets": new_tickets_count},
                )
        await self.uow.commit()

        for revoked in refunded:
            if await self.ticket_import_service.revoke_ticket(revoked):
                revoked_tickets_count += 1
        await self.uow.commit()

        return SyncTicketsOutput(
            new_tickets_count=new_tickets_count,
            revoked_tickets_count=revoked_tickets_count,
        )


class TCloudEventRolesOutput(BaseModel):
    available: bool
    event_roles: list[TCloudEventRoleDTO]


class SetTCloudEventRolesInput(InputModel):
    event_roles: list[TCloudEventRoleDTO] = Field(max_length=100)


class GetTCloudEventRoles:
    def __init__(
        self,
        app_settings_gateway: AppSettingsGateway,
        current_user_provider: CurrentUserProvider,
        perm_service: PermissionService,
        available_sources: AvailableSyncSources,
    ) -> None:
        self.app_settings_gateway = app_settings_gateway
        self.current_user_provider = current_user_provider
        self.perm_service = perm_service
        self.available_sources = available_sources

    async def __call__(self) -> TCloudEventRolesOutput:
        current_user = await self.current_user_provider.require_user()
        await self.perm_service.ensure(
            user=current_user, permission=Permission.TICKETS_MANAGE
        )

        settings = await self.app_settings_gateway.get()
        return TCloudEventRolesOutput(
            available=SyncSource.TCLOUD in self.available_sources,
            event_roles=[
                TCloudEventRoleDTO(event_id=event_id, role=role)
                for event_id, role in settings.tickets.tcloud_event_roles.items()
            ],
        )


class SetTCloudEventRoles:
    def __init__(
        self,
        app_settings_gateway: AppSettingsGateway,
        current_user_provider: CurrentUserProvider,
        perm_service: PermissionService,
        uow: UnitOfWork,
    ) -> None:
        self.app_settings_gateway = app_settings_gateway
        self.current_user_provider = current_user_provider
        self.perm_service = perm_service
        self.uow = uow

    async def __call__(self, data: SetTCloudEventRolesInput) -> None:
        current_user = await self.current_user_provider.require_user()
        await self.perm_service.ensure(
            user=current_user, permission=Permission.TICKETS_MANAGE
        )

        settings = await self.app_settings_gateway.get_for_update()
        settings.set_tcloud_event_roles(
            {item.event_id: item.role for item in data.event_roles}
        )
        await self.app_settings_gateway.save(settings)
        await self.uow.commit()
        logger.info(
            "TicketsCloud event roles updated",
            extra={
                "actor_id": str(current_user.id),
                "events": len(settings.tickets.tcloud_event_roles),
            },
        )
