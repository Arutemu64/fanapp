import asyncio
import email.utils
import logging
import random
from datetime import UTC, datetime
from http import HTTPStatus
from typing import Any

import httpx2
from pydantic import BaseModel

from fanfan.adapters.api.ticketscloud.dto.order import (
    Order,
    OrderResponse,
    OrdersResponse,
    OrderStatus,
)
from fanfan.adapters.api.ticketscloud.dto.refund import RefundsResponse, RefundStatus

logger = logging.getLogger(__name__)


MAX_ATTEMPTS = 3
RETRY_BASE_DELAY = 0.5
RETRY_MAX_DELAY = 10.0
RETRYABLE_STATUS = frozenset({429, 500, 502, 503, 504})
RETRY_AFTER_MAX_DELAY = 60.0


class TCloudClient:
    def __init__(self, client: httpx2.AsyncClient) -> None:
        self._client = client

    async def _get[T: BaseModel](self, path: str, model: type[T], **params: Any) -> T:
        response = await self._request_with_retry(path, params)
        return model.model_validate_json(response.content, strict=True)

    async def _request_with_retry(
        self, path: str, params: dict[str, Any]
    ) -> httpx2.Response:
        attempt = 0
        while True:
            attempt += 1
            try:
                response = await self._client.get(path, params=params)
                response.raise_for_status()
            except (httpx2.TransportError, httpx2.HTTPStatusError) as error:
                if attempt >= MAX_ATTEMPTS or not _is_retryable(error):
                    raise
                delay = _retry_delay(error, attempt)
                if delay > RETRY_AFTER_MAX_DELAY:
                    raise
                logger.warning(
                    "Retrying vendor request after transient error",
                    extra={"path": path, "attempt": attempt, "delay": delay},
                    exc_info=error,
                )
                await asyncio.sleep(delay)
            else:
                return response

    async def get_orders(
        self, status: OrderStatus, page: int = 1, page_size: int = 200
    ) -> OrdersResponse:
        return await self._get(
            "resources/orders",
            OrdersResponse,
            status=status.value,
            page=page,
            page_size=page_size,
        )

    async def get_refunds(
        self, status: RefundStatus, page: int = 1, page_size: int = 200
    ) -> RefundsResponse:
        return await self._get(
            "resources/refund_requests",
            RefundsResponse,
            status=status.value,
            page=page,
            page_size=page_size,
        )

    async def get_order(self, order_id: str) -> Order | None:
        try:
            response = await self._get(f"resources/orders/{order_id}", OrderResponse)
        except httpx2.HTTPStatusError as error:
            if error.response.status_code == HTTPStatus.NOT_FOUND:
                return None
            raise
        return response.data


def _is_retryable(error: httpx2.TransportError | httpx2.HTTPStatusError) -> bool:
    if isinstance(error, httpx2.HTTPStatusError):
        return error.response.status_code in RETRYABLE_STATUS
    return True


def _retry_delay(
    error: httpx2.TransportError | httpx2.HTTPStatusError, attempt: int
) -> float:
    if isinstance(error, httpx2.HTTPStatusError):
        retry_after = _parse_retry_after(error.response.headers.get("Retry-After"))
        if retry_after is not None:
            return retry_after
    capped = min(RETRY_MAX_DELAY, RETRY_BASE_DELAY * 2 ** (attempt - 1))
    return float(capped * random.uniform(0.5, 1.5))  # noqa: S311


def _parse_retry_after(value: str | None) -> float | None:
    """Seconds to wait from a Retry-After header, or None if absent or unusable.

    Handles both RFC 9110 forms: delay-seconds ("120") and an HTTP-date.
    """
    if value is None:
        return None
    value = value.strip()
    if value.isdigit():
        return float(value)

    try:
        retry_at = email.utils.parsedate_to_datetime(value)
    except TypeError, ValueError:
        return None
    if retry_at.tzinfo is None:
        retry_at = retry_at.replace(tzinfo=UTC)
    seconds = (retry_at - datetime.now(UTC)).total_seconds()
    return max(0.0, seconds)
