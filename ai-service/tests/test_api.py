from uuid import uuid4

from fastapi.testclient import TestClient

from app.main import app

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
