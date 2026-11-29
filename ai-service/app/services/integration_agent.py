import json
import os
import re
import time
from typing import Any

from opentelemetry import trace
from opentelemetry.trace import Status, StatusCode
from pydantic_ai import Agent

from app.models.integration_analysis import (
    IntegrationAnalysisDraft,
    IntegrationAnalysisRequest,
    IntegrationAnalysisResult,
)
from app.observability.costs import calculate_usage_cost
from app.services.settings import Settings

SENSITIVE_PAYLOAD_KEY_PARTS = (
    "accesskey",
    "address",
    "apikey",
    "authorization",
    "birthdate",
    "cookie",
    "customerid",
    "customername",
    "dateofbirth",
    "email",
    "firstname",
    "fullname",
    "lastname",
    "mobile",
    "password",
    "phone",
    "secret",
    "token",
)
OMITTED_SPEC_KEYS = {"default", "example", "examples", "security", "securityschemes", "servers"}
EMAIL_PATTERN = re.compile(r"\b[A-Z0-9._%+-]+@[A-Z0-9.-]+\.[A-Z]{2,}\b", re.IGNORECASE)
BEARER_PATTERN = re.compile(r"\bBearer\s+[A-Z0-9._~+/-]+=*", re.IGNORECASE)
CREDENTIAL_ASSIGNMENT_PATTERN = re.compile(
    r"\b((?:api[_-]?key|access[_-]?token|client[_-]?secret|password|token)\s*[:=]\s*)[^\s,;&]+",
    re.IGNORECASE,
)
BASIC_PATTERN = re.compile(r"\bBasic\s+[A-Z0-9+/=]{8,}", re.IGNORECASE)
TARGET_FIELDS = {
    "Order": {"orderNumber", "customerId", "items[].productId", "items[].quantity"},
    "Shipment": {
        "shipmentNumber",
        "orderId",
        "carrierId",
        "status",
        "events[].eventType",
        "events[].occurredAt",
        "events[].description",
    },
}


def sanitize_inputs(
    specification: dict[str, Any],
    samples: list[dict[str, Any]],
) -> tuple[dict[str, Any], list[dict[str, Any]], int]:
    redacted_count = 0

    def clean_text(value: str) -> str:
        nonlocal redacted_count
        value, email_count = EMAIL_PATTERN.subn("[REDACTED_EMAIL]", value)
        value, bearer_count = BEARER_PATTERN.subn("[REDACTED_CREDENTIAL]", value)
        value, assignment_count = CREDENTIAL_ASSIGNMENT_PATTERN.subn(
            r"\1[REDACTED_CREDENTIAL]",
            value,
        )
        value, basic_count = BASIC_PATTERN.subn("[REDACTED_CREDENTIAL]", value)
        redacted_count += email_count + bearer_count + assignment_count + basic_count
        return value

    def clean_spec(value: Any) -> Any:
        if isinstance(value, dict):
            return {
                key: clean_spec(item)
                for key, item in value.items()
                if re.sub(r"[^a-z]", "", key.lower()) not in OMITTED_SPEC_KEYS
            }
        if isinstance(value, list):
            return [clean_spec(item) for item in value]
        if isinstance(value, str):
            return clean_text(value)
        return value

    def clean_payload(value: Any) -> Any:
        nonlocal redacted_count
        if isinstance(value, dict):
            cleaned: dict[str, Any] = {}
            for key, item in value.items():
                normalized_key = re.sub(r"[^a-z]", "", key.lower())
                if any(part in normalized_key for part in SENSITIVE_PAYLOAD_KEY_PARTS):
                    cleaned[key] = "[REDACTED]"
                    redacted_count += 1
                else:
                    cleaned[key] = clean_payload(item)
            return cleaned
        if isinstance(value, list):
            return [clean_payload(item) for item in value]
        if isinstance(value, str):
            return clean_text(value)
        return value

    sanitized_specification = clean_spec(specification)
    sanitized_samples = [clean_payload(sample) for sample in samples]
    return sanitized_specification, sanitized_samples, redacted_count


class IntegrationAgent:
    """Creates declarative mapping proposals from supplied documents; it performs no network calls."""

    def __init__(self, settings: Settings) -> None:
        self.settings = settings
        self.agent: Agent | None = None

    async def analyze(self, request: IntegrationAnalysisRequest) -> IntegrationAnalysisResult:
        started = time.perf_counter()
        with trace.get_tracer(__name__).start_as_current_span("integration-analysis") as span:
            span.set_attribute("langfuse.trace.name", "integration-analysis")
            span.set_attribute("langfuse.trace.metadata.correlation_id", request.correlation_id)
            span.set_attribute("langfuse.trace.metadata.agent_version", self.settings.integration_agent_version)
            span.set_attribute("langfuse.trace.metadata.prompt_version", self.settings.integration_prompt_version)
            span.set_attribute("picochain.agent_task_id", str(request.agent_task_id))
            span.set_attribute("picochain.integration.target_resource", request.target_resource)
            try:
                if self.settings.llm_provider == "none":
                    raise RuntimeError("No LLM provider configured; set PICOCHAIN_LLM_PROVIDER for real execution")

                specification, samples, redacted_count = sanitize_inputs(
                    request.api_specification,
                    request.sample_payloads,
                )
                if self.agent is None:
                    if self.settings.openai_api_key:
                        os.environ.setdefault("OPENAI_API_KEY", self.settings.openai_api_key)
                    self.agent = Agent(
                        self.settings.llm_model,
                        output_type=IntegrationAnalysisDraft,
                        system_prompt=(
                            "You are a read-only API Integration Agent. Analyze only the supplied JSON OpenAPI "
                            "document and sanitized sample payloads. Never call external URLs, request credentials, "
                            "or execute transformations. Map only to the listed PicoChain canonical target fields. "
                            "Use the typed transformation operations, describe uncertain fields as manual_review, "
                            "and do not invent facts absent from the source. Generate test cases as data only."
                        ),
                        name="integration-agent",
                        instrument=True,
                    )

                canonical_fields = ", ".join(sorted(TARGET_FIELDS[request.target_resource]))
                prompt = (
                    f"Integration: {request.integration_name}\n"
                    f"Target resource: {request.target_resource}\n"
                    f"Allowed target fields: {canonical_fields}\n"
                    f"Redacted values: {redacted_count}\n"
                    f"OpenAPI JSON:\n{json.dumps(specification, ensure_ascii=False)}\n"
                    f"Sanitized sample payloads:\n{json.dumps(samples, ensure_ascii=False)}\n"
                    "Return source-to-target mappings, declarative validation rules, and data-only test cases."
                )
                result = await self.agent.run(prompt)
                unsupported_targets = {
                    mapping.target_field
                    for mapping in result.output.mappings
                    if mapping.target_field not in TARGET_FIELDS[request.target_resource]
                }
                if unsupported_targets:
                    raise ValueError(
                        f"Integration Agent returned unsupported target fields: {', '.join(sorted(unsupported_targets))}"
                    )

                usage = result.usage() if callable(getattr(result, "usage", None)) else None
                input_tokens = int(getattr(usage, "input_tokens", 0) or 0)
                output_tokens = int(getattr(usage, "output_tokens", 0) or 0)
                cost = calculate_usage_cost(self.settings, input_tokens, output_tokens)
                span.set_attribute("picochain.integration.name", request.integration_name)
                span.set_attribute("picochain.redacted_value_count", redacted_count)
                span.set_attribute("picochain.input_tokens", input_tokens)
                span.set_attribute("picochain.output_tokens", output_tokens)
                span.set_attribute("picochain.estimated_cost", cost.estimated_cost)
                span.set_attribute("picochain.integration_analysis.duration_ms", (time.perf_counter() - started) * 1000)
                return IntegrationAnalysisResult(
                    integration_name=request.integration_name,
                    target_resource=request.target_resource,
                    mappings=result.output.mappings,
                    validation_rules=result.output.validation_rules,
                    test_cases=result.output.test_cases,
                    findings=result.output.findings,
                    redacted_value_count=redacted_count,
                    agent_version=self.settings.integration_agent_version,
                    prompt_version=self.settings.integration_prompt_version,
                    model_identifier=self.settings.llm_model,
                    input_tokens=input_tokens,
                    output_tokens=output_tokens,
                    estimated_cost=cost.estimated_cost,
                )
            except Exception as error:
                span.record_exception(error)
                span.set_status(Status(StatusCode.ERROR, type(error).__name__))
                raise
