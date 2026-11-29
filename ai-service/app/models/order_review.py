from uuid import UUID

from pydantic import BaseModel, ConfigDict, Field


def _to_camel(value: str) -> str:
    first, *rest = value.split("_")
    return first + "".join(part.capitalize() for part in rest)


class OrderReviewItem(BaseModel):
    model_config = ConfigDict(alias_generator=_to_camel, populate_by_name=True)

    product_id: UUID
    product_name: str
    product_sku: str
    quantity: int


class OrderReviewContext(BaseModel):
    model_config = ConfigDict(alias_generator=_to_camel, populate_by_name=True)

    order_id: UUID
    order_number: str
    status: str
    customer_name: str
    validation_errors: list[str]
    items: list[OrderReviewItem]


class OrderReviewRequest(BaseModel):
    model_config = ConfigDict(alias_generator=_to_camel, populate_by_name=True)

    order_id: UUID
    agent_task_id: UUID
    correlation_id: str = Field(min_length=1)
    context: OrderReviewContext


class OrderReviewDraft(BaseModel):
    findings: list[str] = Field(min_length=1)
    evidence: list[str] = Field(min_length=1)
    recommended_next_step: str = Field(min_length=1)


class OrderReviewResult(BaseModel):
    model_config = ConfigDict(alias_generator=_to_camel, populate_by_name=True)

    order_id: UUID
    order_number: str
    status: str
    customer_name: str
    validation_passed: bool
    validation_errors: list[str]
    findings: list[str]
    evidence: list[str]
    recommended_next_step: str
    inventory_checked: bool = False
    agent_version: str
    prompt_version: str
    model_identifier: str
    input_tokens: int = 0
    output_tokens: int = 0
    estimated_cost: float = 0.0
