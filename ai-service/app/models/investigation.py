from typing import Literal
from uuid import UUID

from pydantic import BaseModel, Field


class InvestigationRequest(BaseModel):
    shipment_id: UUID
    correlation_id: str = Field(min_length=1)
    trace_parent: str | None = None
    agent_task_id: UUID | None = None


class InvestigationResult(BaseModel):
    shipment_id: UUID
    probable_cause: str = Field(min_length=1)
    evidence: list[str] = Field(min_length=1)
    recommended_action: str = Field(min_length=1)
    requires_approval: bool = True
    confidence: float = Field(ge=0, le=1)
    decision_summary: str = Field(min_length=1)
    proposed_action_type: Literal["CarrierContact", "UpdateShipmentStatus"] = "CarrierContact"
    new_shipment_status: Literal["InTransit", "Delivered", "Delayed"] | None = None
    agent_version: str = "shipment-agent-v1"
    prompt_version: str = "shipment-investigation-v1"
    model_identifier: str = "unknown"
    input_tokens: int = 0
    output_tokens: int = 0
    estimated_cost: float = 0.0
