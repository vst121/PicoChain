from types import SimpleNamespace
from uuid import uuid4

import pytest
from pydantic import ValidationError

from app.models.integration_analysis import (
    FieldMapping,
    IntegrationAnalysisDraft,
    IntegrationAnalysisRequest,
    IntegrationTestCase,
    IntegrationValidationRule,
    TransformationStep,
)
from app.services.integration_agent import IntegrationAgent, sanitize_inputs
from app.services.settings import Settings


def _request() -> IntegrationAnalysisRequest:
    return IntegrationAnalysisRequest(
        integrationName="Northwind Partner",
        targetResource="Order",
        correlationId="integration-test",
        agentTaskId=uuid4(),
        apiSpecification={"openapi": "3.0.3", "paths": {"/orders": {"post": {}}}},
        samplePayloads=[{"email": "buyer@example.com", "orderNumber": "ORD-1"}],
    )


def test_request_rejects_oversized_specification_and_samples() -> None:
    with pytest.raises(ValidationError):
        IntegrationAnalysisRequest(
            integrationName="Partner",
            targetResource="Order",
            correlationId="too-large-spec",
            agentTaskId=uuid4(),
            apiSpecification={
                "openapi": "3.0.3",
                "paths": {"/orders": {"description": "x" * 100_000}},
            },
            samplePayloads=[{}],
        )

    with pytest.raises(ValidationError):
        IntegrationAnalysisRequest(
            integrationName="Partner",
            targetResource="Order",
            correlationId="too-large-sample",
            agentTaskId=uuid4(),
            apiSpecification={"openapi": "3.0.3", "paths": {"/orders": {}}},
            samplePayloads=[{"description": "x" * 50_001}],
        )

def test_request_requires_openapi_three_with_at_least_one_path() -> None:
    for specification in (
        {"openapi": "2.0", "paths": {"/orders": {}}},
        {"openapi": "3.0.3", "paths": {}},
    ):
        with pytest.raises(ValidationError):
            IntegrationAnalysisRequest(
                integrationName="Partner",
                targetResource="Order",
                correlationId="invalid-specification",
                agentTaskId=uuid4(),
                apiSpecification=specification,
                samplePayloads=[{}],
            )


def test_sanitizer_redacts_sensitive_values_and_removes_spec_examples() -> None:
    specification, samples, count = sanitize_inputs(
        {
            "openapi": "3.0.3",
            "info": {
                "description": "Use https://partner.example/orders?api_key=spec-secret and Basic YWJjOnNlY3JldA=="
            },
            "servers": [{"url": "https://partner.example"}],
            "paths": {"/orders": {"post": {"example": {"email": "person@example.com"}}}},
        },
        [{
            "customerName": "Jane Doe",
            "customerId": "customer-123",
            "contact": {"email": "person@example.com"},
            "emailAddress": "second@example.com",
            "x-api-key": "partner-secret",
            "auth": "Bearer abc.def.ghi",
        }],
    )

    assert "servers" not in specification
    assert "spec-secret" not in specification["info"]["description"]
    assert "YWJjOnNlY3JldA==" not in specification["info"]["description"]
    assert "example" not in specification["paths"]["/orders"]["post"]
    assert samples[0]["customerName"] == "[REDACTED]"
    assert samples[0]["customerId"] == "[REDACTED]"
    assert samples[0]["contact"]["email"] == "[REDACTED]"
    assert samples[0]["emailAddress"] == "[REDACTED]"
    assert samples[0]["x-api-key"] == "[REDACTED]"
    assert samples[0]["auth"] == "[REDACTED_CREDENTIAL]"
    assert count == 8


@pytest.mark.asyncio
async def test_integration_agent_returns_typed_analysis_and_usage_metadata() -> None:
    agent = IntegrationAgent(
        Settings(
            llm_provider="openai",
            integration_agent_version="integration-agent-test",
            integration_prompt_version="integration-prompt-test",
        )
    )

    class StubAgent:
        async def run(self, _prompt: str) -> SimpleNamespace:
            return SimpleNamespace(
                output=IntegrationAnalysisDraft(
                    mappings=[
                        FieldMapping(
                            sourcePath="order_no",
                            targetField="orderNumber",
                            transformations=[TransformationStep(operation="trim")],
                            confidence=0.95,
                            rationale="The partner field contains the order number.",
                        )
                    ],
                    validation_rules=[
                        IntegrationValidationRule(
                            sourcePath="order_no",
                            ruleType="required",
                            severity="error",
                            description="An order number is required.",
                        )
                    ],
                    test_cases=[
                        IntegrationTestCase(
                            name="valid order sample",
                            payload={"order_no": "ORD-1"},
                            expectedValid=True,
                            expectedFindings=[],
                        )
                    ],
                    findings=["The supplied specification includes an order endpoint."],
                ),
                usage=lambda: SimpleNamespace(input_tokens=20, output_tokens=10),
            )

    agent.agent = StubAgent()
    result = await agent.analyze(_request())

    assert result.mappings[0].target_field == "orderNumber"
    assert result.validation_rules[0].rule_type == "required"
    assert result.test_cases[0].expected_valid is True
    assert result.redacted_value_count == 1
    assert result.agent_version == "integration-agent-test"
    assert result.prompt_version == "integration-prompt-test"
    assert result.input_tokens == 20
    assert result.output_tokens == 10


@pytest.mark.asyncio
async def test_integration_agent_rejects_targets_outside_the_canonical_resource() -> None:
    agent = IntegrationAgent(Settings(llm_provider="openai"))

    class StubAgent:
        async def run(self, _prompt: str) -> SimpleNamespace:
            return SimpleNamespace(
                output=IntegrationAnalysisDraft(
                    mappings=[
                        FieldMapping(
                            sourcePath="order_no",
                            targetField="shipmentNumber",
                            transformations=[],
                            confidence=0.5,
                            rationale="Unsupported for an order.",
                        )
                    ],
                    validation_rules=[],
                    test_cases=[],
                    findings=[],
                ),
                usage=lambda: None,
            )

    agent.agent = StubAgent()

    with pytest.raises(ValueError, match="unsupported target fields"):
        await agent.analyze(_request())


@pytest.mark.asyncio
async def test_integration_agent_fails_explicitly_without_a_provider() -> None:
    agent = IntegrationAgent(Settings(llm_provider="none"))

    with pytest.raises(RuntimeError, match="No LLM provider configured"):
        await agent.analyze(_request())
