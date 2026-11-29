from uuid import uuid4

from fastapi.testclient import TestClient

from app.main import app, integration_agent, order_agent
from app.models.integration_analysis import IntegrationAnalysisResult
from app.models.order_review import OrderReviewResult

client = TestClient(app)


def test_health_returns_service_status() -> None:
    response = client.get("/health")

    assert response.status_code == 200
    assert response.json() == {"status": "ok", "service": "picochain-ai-service"}


def test_investigation_requires_correlation_id() -> None:
    response = client.post(
        "/api/v1/investigations",
        json={"shipment_id": str(uuid4())},
    )

    assert response.status_code == 422


def test_investigation_is_unavailable_without_llm_provider() -> None:
    response = client.post(
        "/api/v1/investigations",
        json={"shipment_id": str(uuid4()), "correlation_id": "test-correlation"},
    )

    # Development mode must be explicit; it must not pretend an AI decision occurred.
    assert response.status_code == 503
    assert "No LLM provider configured" in response.json()["detail"]


def test_evaluation_accepts_camel_case_api_payload_and_returns_camel_case_result() -> None:
    response = client.post(
        "/api/v1/evaluations",
        json={
            "agentTaskId": str(uuid4()),
            "scenarioId": "traffic-delay",
            "agentVersion": "shipment-agent-v2",
            "promptVersion": "shipment-investigation-v2",
            "modelIdentifier": "openai:gpt-test",
            "inputTokens": 120,
            "outputTokens": 30,
            "estimatedCost": 0.004,
            "result": {
                "shipment_id": str(uuid4()),
                "probable_cause": "Regional traffic disruption",
                "evidence": ["Traffic disruption was reported by the carrier."],
                "recommended_action": "Contact the carrier for a revised ETA.",
                "requires_approval": True,
                "confidence": 0.9,
                "decision_summary": "Carrier evidence supports a traffic delay.",
            },
        },
    )

    assert response.status_code == 200
    result = response.json()
    assert result["scenarioId"] == "traffic-delay"
    assert result["agentTaskId"]
    assert result["evaluatorType"] == "deterministic"
    assert result["agentVersion"] == "shipment-agent-v2"
    assert result["promptVersion"] == "shipment-investigation-v2"
    assert result["modelIdentifier"] == "openai:gpt-test"
    assert result["inputTokens"] == 120
    assert result["outputTokens"] == 30
    assert result["estimatedCost"] == 0.004


def test_evaluation_dataset_returns_repeatable_results_and_comparison() -> None:
    agent_task_id = str(uuid4())
    response = client.post(
        "/api/v1/evaluations/dataset",
        json=[
            {
                "agentTaskId": agent_task_id,
                "scenarioId": "traffic-delay",
                "agentVersion": "shipment-agent-v2",
                "promptVersion": "shipment-investigation-v2",
                "modelIdentifier": "openai:gpt-test",
                "result": {
                    "shipment_id": str(uuid4()),
                    "probable_cause": "Regional traffic disruption",
                    "evidence": ["Traffic disruption was reported by the carrier."],
                    "recommended_action": "Contact the carrier for a revised ETA.",
                    "requires_approval": True,
                    "confidence": 0.9,
                    "decision_summary": "Carrier evidence supports a traffic delay.",
                },
            }
        ],
    )

    assert response.status_code == 200
    result = response.json()
    assert len(result["results"]) == 1
    assert result["results"][0]["agentTaskId"] == agent_task_id
    assert result["comparison"]["count"] == 1


def test_order_review_requires_backend_context() -> None:
    response = client.post(
        "/api/v1/order-reviews",
        json={"orderId": str(uuid4()), "agentTaskId": str(uuid4()), "correlationId": "order-review"},
    )

    assert response.status_code == 422


def test_order_review_is_unavailable_without_an_llm_provider() -> None:
    order_id = str(uuid4())
    response = client.post(
        "/api/v1/order-reviews",
        json={
            "orderId": order_id,
            "agentTaskId": str(uuid4()),
            "correlationId": "order-review",
            "context": {
                "orderId": order_id,
                "orderNumber": "ORD-2001",
                "status": "Received",
                "customerName": "Northwind",
                "validationErrors": [],
                "items": [],
            },
        },
    )

    assert response.status_code == 503
    assert "No LLM provider configured" in response.json()["detail"]


def test_order_review_returns_read_only_analysis(monkeypatch) -> None:
    order_id = uuid4()
    agent_task_id = uuid4()

    async def review(_request):
        return OrderReviewResult(
            order_id=order_id,
            order_number="ORD-2001",
            status="Validated",
            customer_name="Northwind",
            validation_passed=True,
            validation_errors=[],
            findings=["The order passed backend validation."],
            evidence=["status=Validated"],
            recommended_next_step="Confirm inventory before fulfillment.",
            agent_version="order-agent-test",
            prompt_version="order-review-test",
            model_identifier="openai:gpt-test",
        )

    monkeypatch.setattr(order_agent, "review", review)
    response = client.post(
        "/api/v1/order-reviews",
        json={
            "orderId": str(order_id),
            "agentTaskId": str(agent_task_id),
            "correlationId": "order-review",
            "context": {
                "orderId": str(order_id),
                "orderNumber": "ORD-2001",
                "status": "Validated",
                "customerName": "Northwind",
                "validationErrors": [],
                "items": [],
            },
        },
    )

    assert response.status_code == 200
    result = response.json()
    assert result["orderId"] == str(order_id)
    assert result["validationPassed"] is True
    assert result["inventoryChecked"] is False
    assert result["agentVersion"] == "order-agent-test"


def test_integration_analysis_returns_typed_mapping_proposals(monkeypatch) -> None:
    agent_task_id = uuid4()

    async def analyze(_request):
        return IntegrationAnalysisResult(
            integration_name="Northwind Partner",
            target_resource="Order",
            mappings=[],
            validation_rules=[],
            test_cases=[],
            findings=["No direct field matches were found."],
            redacted_value_count=1,
            agent_version="integration-agent-test",
            prompt_version="integration-prompt-test",
            model_identifier="openai:gpt-test",
            input_tokens=20,
            output_tokens=10,
            estimated_cost=0.001,
        )

    monkeypatch.setattr(integration_agent, "analyze", analyze)
    response = client.post(
        "/api/v1/integration-analyses",
        json={
            "integrationName": "Northwind Partner",
            "targetResource": "Order",
            "correlationId": "integration-api-test",
            "agentTaskId": str(agent_task_id),
            "apiSpecification": {"openapi": "3.0.3", "paths": {"/orders": {}}},
            "samplePayloads": [{"email": "buyer@example.com"}],
        },
    )

    assert response.status_code == 200
    result = response.json()
    assert result["integrationName"] == "Northwind Partner"
    assert result["targetResource"] == "Order"
    assert result["findings"] == ["No direct field matches were found."]
    assert result["redactedValueCount"] == 1
    assert result["agentVersion"] == "integration-agent-test"
    assert result["inputTokens"] == 20


def test_integration_analysis_is_unavailable_without_an_llm_provider(monkeypatch) -> None:
    from app.main import IntegrationAgent
    from app.services.settings import Settings

    monkeypatch.setattr(
        "app.main.integration_agent",
        IntegrationAgent(Settings(llm_provider="none")),
    )
    response = client.post(
        "/api/v1/integration-analyses",
        json={
            "integrationName": "Northwind Partner",
            "targetResource": "Order",
            "correlationId": "integration-no-provider-test",
            "agentTaskId": str(uuid4()),
            "apiSpecification": {"openapi": "3.0.3", "paths": {"/orders": {}}},
            "samplePayloads": [{}],
        },
    )

    assert response.status_code == 503
    assert "No LLM provider configured" in response.json()["detail"]
