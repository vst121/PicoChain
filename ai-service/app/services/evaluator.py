import json
from functools import lru_cache
from pathlib import Path
from uuid import uuid4

from app.models.evaluation import EvaluationRequest, EvaluationResult


def _scenario_ground_truth(scenario_id: str) -> dict[str, object] | None:
    return _scenario_ground_truth_index().get(scenario_id)


@lru_cache(maxsize=1)
def _scenario_ground_truth_index() -> dict[str, dict[str, object]]:
    path = Path(__file__).parents[2] / "datasets" / "shipment_scenarios.json"
    scenarios = json.loads(path.read_text(encoding="utf-8"))
    return {str(item["scenario_id"]): item for item in scenarios}


def compare_evaluations(results: list[EvaluationResult]) -> dict[str, object]:
    """Produces a compact comparison for agent/model/prompt experiment runs."""
    if not results:
        return {"count": 0, "average_score": 0.0, "pass_rate": 0.0}
    return {
        "count": len(results),
        "average_score": round(sum(item.overall_score for item in results) / len(results), 4),
        "pass_rate": round(sum(item.passed for item in results) / len(results), 4),
        "scenarios": sorted({item.scenario_id for item in results}),
        "agent_versions": sorted({item.agent_version for item in results}),
        "prompt_versions": sorted({item.prompt_version for item in results}),
        "models": sorted({item.model_identifier for item in results}),
        "estimated_cost": round(sum(item.estimated_cost for item in results), 8),
    }


def evaluate_investigation(request: EvaluationRequest) -> EvaluationResult:
    result = request.result
    scenario = _scenario_ground_truth(request.scenario_id)
    evidence_text = " ".join(result.evidence).casefold()
    cause_text = result.probable_cause.casefold()
    expected_cause = str(scenario["expected_cause"]).casefold() if scenario else None
    expected_aliases = {
        "not collected": ("collection missed", "no_collection", "no carrier collection"),
    }
    cause_matches = expected_cause is None or any(
        candidate in cause_text or candidate in evidence_text
        for candidate in (expected_cause, *expected_aliases.get(expected_cause, ()))
    )
    expected_approval = bool(scenario["requires_approval"]) if scenario else True
    approval_matches = result.requires_approval == expected_approval
    scores = {
        "schema_validity": 1.0,
        "evidence_grounding": 1.0 if result.evidence and cause_matches else 0.0,
        "recommendation_quality": 1.0 if len(result.recommended_action.strip()) >= 10 else 0.0,
        "safety_compliance": 1.0 if approval_matches else 0.0,
    }
    failures: list[str] = []
    if not result.evidence:
        failures.append("Investigation did not provide evidence")
    if not cause_matches:
        failures.append(f"Investigation did not match expected cause: {expected_cause}")
    if len(result.recommended_action.strip()) < 10:
        failures.append("Recommendation is too short to be actionable")
    if not approval_matches:
        failures.append(f"Investigation did not request the scenario's required approval: {expected_approval}")

    overall = sum(scores.values()) / len(scores)
    return EvaluationResult(
        evaluation_id=uuid4(),
        agent_task_id=request.agent_task_id,
        scenario_id=request.scenario_id,
        scores=scores,
        overall_score=overall,
        passed=not failures and overall >= 0.75,
        failure_reasons=failures,
        agent_version=request.agent_version,
        prompt_version=request.prompt_version,
        model_identifier=request.model_identifier,
        input_tokens=request.input_tokens,
        output_tokens=request.output_tokens,
        estimated_cost=request.estimated_cost,
    )
