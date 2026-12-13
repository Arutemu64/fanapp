from typing import Literal

from fastapi import APIRouter
from pydantic import BaseModel

debug_router = APIRouter(tags=["Debug"], prefix="/debug")


class HealthCheckOutput(BaseModel):
    status: Literal["healthy"]


@debug_router.get("/health")
def health_check() -> HealthCheckOutput:
    return HealthCheckOutput(status="healthy")
