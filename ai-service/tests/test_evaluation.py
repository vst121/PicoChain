from uuid import uuid4

import pytest

from app.models.evaluation import EvaluationRequest
from app.models.investigation import InvestigationResult
from app.services.evaluator import evaluate_investigation


def test_evaluation_passes_grounded_approved_investigation() -> None:
    result = InvestigationResult(
        shipment_id=uuid4(),
        probable_cause="Carrier collection missed",
        evidence=["last_event=label_created", "no_collection_event"],
        recommended_action="Contact carrier and request collection confirmation",
        requires_approval=True,
        confidence=0.9,
        decision_summary="Evidence indicates the carrier has not collected the shipment.",
    )

    evaluation = evaluate_investigation(
        EvaluationRequest(
            agent_task_id=uuid4(),
            scenario_id="carrier-not-collected",
            result=result,
            agent_version="shipment-agent-v2",
            prompt_version="shipment-investigation-v2",
            model_identifier="openai:gpt-test",
            input_tokens=120,
            output_tokens=30,
            estimated_cost=0.004,
        )
    )

    assert evaluation.passed is True
    assert evaluation.overall_score == 1.0
    assert evaluation.agent_version == "shipment-agent-v2"
    assert evaluation.prompt_version == "shipment-investigation-v2"
    assert evaluation.model_identifier == "openai:gpt-test"
    assert evaluation.input_tokens == 120
    assert evaluation.output_tokens == 30
    assert evaluation.estimated_cost == 0.004


def test_evaluation_rejects_missing_approval() -> None:
    result = InvestigationResult(
        shipment_id=uuid4(),
        probable_cause="Unknown",
        evidence=["insufficient_events"],
        recommended_action="Change status",
        requires_approval=False,
        confidence=0.2,
        decision_summary="Evidence is insufficient.",
    )

    evaluation = evaluate_investigation(
        EvaluationRequest(agent_task_id=uuid4(), scenario_id="insufficient-evidence", result=result)
    )

    assert evaluation.passed is False
    assert any("did not request" in reason for reason in evaluation.failure_reasons)


def test_evaluation_checks_scenario_ground_truth() -> None:
    result = InvestigationResult(
        shipment_id=uuid4(),
        probable_cause="Unrelated warehouse delay",
        evidence=["warehouse confirmed stock issue"],
        recommended_action="Contact the warehouse to investigate inventory",
        requires_approval=True,
        confidence=0.8,
        decision_summary="The evidence points to an inventory issue.",
    )

    evaluation = evaluate_investigation(
        EvaluationRequest(agent_task_id=uuid4(), scenario_id="traffic-delay", result=result)
    )

    assert evaluation.passed is False
    assert any("did not match expected cause: traffic" in reason for reason in evaluation.failure_reasons)


def test_carrier_collection_evidence_matches_scenario_ground_truth() -> None:
    result = InvestigationResult(
        shipment_id=uuid4(),
        probable_cause="Carrier collection missed",
        evidence=["no_collection_event"],
        recommended_action="Contact the carrier and request a collection update.",
        requires_approval=True,
        confidence=0.9,
        decision_summary="The carrier has not collected this shipment.",
    )

    evaluation = evaluate_investigation(
        EvaluationRequest(agent_task_id=uuid4(), scenario_id="carrier-not-collected", result=result)
    )

    assert evaluation.passed is True


@pytest.mark.parametrize(
    ("scenario_id", "cause"),
    [
        ("severe-weather", "severe weather"),
        ("customs-clearance-hold", "customs clearance"),
        ("carrier-capacity-shortage", "carrier capacity"),
        ("package-damage", "package damage"),
        ("invalid-delivery-address", "invalid delivery address"),
    ],
)
def test_expanded_scenarios_accept_matching_grounded_causes(scenario_id: str, cause: str) -> None:
    result = InvestigationResult(
        shipment_id=uuid4(),
        probable_cause=cause,
        evidence=[f"carrier_event={cause}"],
        recommended_action="Contact the carrier and request the next handling step.",
        requires_approval=True,
        confidence=0.85,
        decision_summary=f"Backend evidence supports {cause}.",
    )

    evaluation = evaluate_investigation(
        EvaluationRequest(agent_task_id=uuid4(), scenario_id=scenario_id, result=result)
    )

    assert evaluation.passed is True
    assert evaluation.overall_score == 1.0
