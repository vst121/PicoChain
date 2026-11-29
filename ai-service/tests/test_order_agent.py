from types import SimpleNamespace
from uuid import uuid4

import pytest

from app.models.order_review import (
    OrderReviewContext,
    OrderReviewDraft,
    OrderReviewRequest,
)
from app.services.order_agent import OrderAgent
from app.services.settings import Settings


@pytest.mark.asyncio
async def test_order_agent_derives_validation_from_backend_status_and_never_claims_inventory() -> None:
    order_id = uuid4()
    request = OrderReviewRequest(
        order_id=order_id,
        agent_task_id=uuid4(),
        correlation_id="order-review-test",
        context=OrderReviewContext(
            order_id=order_id,
            order_number="ORD-2001",
            status="Received",
            customer_name="Northwind",
            validation_errors=[],
            items=[],
        ),
    )
    agent = OrderAgent(Settings(llm_provider="openai", order_agent_version="order-agent-test"))

    class StubAgent:
        async def run(self, _prompt: str) -> SimpleNamespace:
            return SimpleNamespace(
                output=OrderReviewDraft(
                    findings=["The order has not been validated."],
                    evidence=["status=Received"],
                    recommended_next_step="Run backend order validation.",
                ),
                usage=lambda: SimpleNamespace(input_tokens=10, output_tokens=5),
            )

    agent.agent = StubAgent()

    result = await agent.review(request)

    assert result.validation_passed is False
    assert result.inventory_checked is False
    assert result.agent_version == "order-agent-test"
    assert result.input_tokens == 10


@pytest.mark.asyncio
async def test_order_agent_rejects_context_for_a_different_order() -> None:
    request = OrderReviewRequest(
        order_id=uuid4(),
        agent_task_id=uuid4(),
        correlation_id="order-review-test",
        context=OrderReviewContext(
            order_id=uuid4(),
            order_number="ORD-2001",
            status="Received",
            customer_name="Northwind",
            validation_errors=[],
            items=[],
        ),
    )
    agent = OrderAgent(Settings(llm_provider="openai"))

    with pytest.raises(ValueError, match="does not match"):
        await agent.review(request)
