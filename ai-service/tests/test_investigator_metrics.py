from types import SimpleNamespace
from uuid import uuid4

import pytest
from opentelemetry.sdk.metrics import MeterProvider
from opentelemetry.sdk.metrics.export import InMemoryMetricReader

from app.models.investigation import InvestigationResult
from app.observability.agent_metrics import AgentMetrics
from app.services.investigator import ShipmentInvestigator
from app.services.settings import Settings


def _metric_points(reader: InMemoryMetricReader, name: str) -> list:
    return [
        point
        for resource_metrics in reader.get_metrics_data().resource_metrics
        for scope_metrics in resource_metrics.scope_metrics
        for metric in scope_metrics.metrics
        if metric.name == name
        for point in metric.data.data_points
    ]


@pytest.mark.asyncio
async def test_investigation_records_duration_tokens_and_estimated_cost(monkeypatch):
    reader = InMemoryMetricReader()
    meter_provider = MeterProvider(metric_readers=[reader])
    settings = Settings(
        llm_provider="openai",
        llm_model="openai:test-model",
        agent_version="shipment-agent-test",
        prompt_version="shipment-prompt-test",
        model_cost_per_1k_input_tokens=0.01,
        model_cost_per_1k_output_tokens=0.02,
    )
    investigator = ShipmentInvestigator(settings, AgentMetrics(meter_provider.get_meter("test")))
    shipment_id = uuid4()
    investigator.context_tool.get = _async_context
    monkeypatch.setattr(
        "app.services.investigator.retrieve_relevant_context",
        lambda *_: {"events": [{}]},
    )
    investigator.agent = _FakeAgent(
        InvestigationResult(
            shipment_id=shipment_id,
            probable_cause="Traffic delay",
            evidence=["Carrier reported traffic."],
            recommended_action="Contact carrier",
            confidence=0.9,
            decision_summary="Carrier evidence supports a traffic delay.",
        ),
        SimpleNamespace(input_tokens=100, output_tokens=50),
    )

    try:
        result = await investigator.investigate(shipment_id)

        assert result.input_tokens == 100
        assert result.output_tokens == 50
        investigation_points = _metric_points(reader, "picochain.agent.investigations")
        assert len(investigation_points) == 1
        assert investigation_points[0].value == 1
        assert investigation_points[0].attributes["outcome"] == "success"
        assert _metric_points(reader, "picochain.agent.investigation.duration")[0].sum >= 0
        token_points = _metric_points(reader, "picochain.llm.tokens")
        assert {
            point.attributes["gen_ai.token.type"]: point.value
            for point in token_points
        } == {"input": 100, "output": 50}
        cost_points = _metric_points(reader, "picochain.llm.estimated_cost")
        assert cost_points[0].value == 0.002
    finally:
        meter_provider.shutdown()


@pytest.mark.asyncio
async def test_failed_investigation_records_failure_outcome():
    reader = InMemoryMetricReader()
    meter_provider = MeterProvider(metric_readers=[reader])
    investigator = ShipmentInvestigator(
        Settings(llm_provider="openai", llm_model="openai:test-model"),
        AgentMetrics(meter_provider.get_meter("test")),
    )
    investigator.context_tool.get = _async_context
    investigator.agent = _FailedAgent()

    try:
        with pytest.raises(RuntimeError, match="provider unavailable"):
            await investigator.investigate(uuid4())

        points = _metric_points(reader, "picochain.agent.investigations")
        assert len(points) == 1
        assert points[0].value == 1
        assert points[0].attributes["outcome"] == "failure"
        assert points[0].attributes["error.type"] == "RuntimeError"
    finally:
        meter_provider.shutdown()


async def _async_context(_shipment_id: object) -> dict[str, object]:
    return {}


class _FakeAgent:
    def __init__(self, output: InvestigationResult, usage: SimpleNamespace) -> None:
        self.output = output
        self._usage = usage

    async def run(self, _prompt: str) -> SimpleNamespace:
        return SimpleNamespace(output=self.output, usage=lambda: self._usage)


class _FailedAgent:
    async def run(self, _prompt: str) -> None:
        raise RuntimeError("provider unavailable")
