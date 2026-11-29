import os
import time

from opentelemetry import trace
from opentelemetry.trace import Status, StatusCode
from pydantic_ai import Agent

from app.models.order_review import (
    OrderReviewDraft,
    OrderReviewRequest,
    OrderReviewResult,
)
from app.observability.costs import calculate_usage_cost
from app.services.settings import Settings


class OrderAgent:
    """Reviews backend-supplied order facts and never performs business actions."""

    def __init__(self, settings: Settings) -> None:
        self.settings = settings
        self.agent: Agent | None = None

    async def review(self, request: OrderReviewRequest) -> OrderReviewResult:
        started = time.perf_counter()
        with trace.get_tracer(__name__).start_as_current_span("order-review") as span:
            span.set_attribute("langfuse.trace.name", "order-review")
            span.set_attribute("langfuse.trace.metadata.correlation_id", request.correlation_id)
            span.set_attribute("langfuse.trace.metadata.agent_version", self.settings.order_agent_version)
            span.set_attribute("langfuse.trace.metadata.prompt_version", self.settings.order_prompt_version)
            span.set_attribute("picochain.order_id", str(request.order_id))
            span.set_attribute("picochain.agent_task_id", str(request.agent_task_id))
            span.set_attribute("picochain.model", self.settings.llm_model)
            try:
                if request.order_id != request.context.order_id:
                    raise ValueError("Order ID does not match the supplied backend context.")
                if self.settings.llm_provider == "none":
                    raise RuntimeError("No LLM provider configured; set PICOCHAIN_LLM_PROVIDER for real execution")

                if self.agent is None:
                    if self.settings.openai_api_key:
                        os.environ.setdefault("OPENAI_API_KEY", self.settings.openai_api_key)
                    self.agent = Agent(
                        self.settings.llm_model,
                        output_type=OrderReviewDraft,
                        system_prompt=(
                            "You are a read-only logistics Order Agent. Review only the supplied backend facts. "
                            "Explain validation findings using concrete evidence. Never claim inventory was checked: "
                            "inventory data is not supplied. Do not create, edit, validate, approve, or execute orders. "
                            "Recommend that an operator use the backend validation workflow before fulfillment."
                        ),
                        name="order-agent",
                        instrument=True,
                    )

                prompt = (
                    f"Review order {request.context.order_number}. Backend context JSON follows:\n"
                    f"{request.context.model_dump(mode='json', by_alias=True)}\n\n"
                    "Summarize material findings and cite the supplied facts. State the next safe manual step."
                )
                result = await self.agent.run(prompt)
                usage = result.usage() if callable(getattr(result, "usage", None)) else None
                input_tokens = int(getattr(usage, "input_tokens", 0) or 0)
                output_tokens = int(getattr(usage, "output_tokens", 0) or 0)
                cost = calculate_usage_cost(self.settings, input_tokens, output_tokens)
                context = request.context
                validation_passed = context.status == "Validated" and not context.validation_errors
                review = OrderReviewResult(
                    order_id=context.order_id,
                    order_number=context.order_number,
                    status=context.status,
                    customer_name=context.customer_name,
                    validation_passed=validation_passed,
                    validation_errors=context.validation_errors,
                    findings=result.output.findings,
                    evidence=result.output.evidence,
                    recommended_next_step=result.output.recommended_next_step,
                    agent_version=self.settings.order_agent_version,
                    prompt_version=self.settings.order_prompt_version,
                    model_identifier=self.settings.llm_model,
                    input_tokens=input_tokens,
                    output_tokens=output_tokens,
                    estimated_cost=cost.estimated_cost,
                )
                span.set_attribute("picochain.input_tokens", input_tokens)
                span.set_attribute("picochain.output_tokens", output_tokens)
                span.set_attribute("picochain.estimated_cost", cost.estimated_cost)
                span.set_attribute("picochain.validation_passed", validation_passed)
                span.set_attribute("picochain.order_review.duration_ms", (time.perf_counter() - started) * 1000)
                return review
            except Exception as error:
                span.record_exception(error)
                span.set_status(Status(StatusCode.ERROR, type(error).__name__))
                raise
