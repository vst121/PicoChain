from opentelemetry import metrics
from opentelemetry.metrics import Meter


class AgentMetrics:
    def __init__(self, meter: Meter | None = None) -> None:
        meter = meter if meter is not None else metrics.get_meter(__name__)
        self.investigations = meter.create_counter(
            "picochain.agent.investigations",
            unit="{investigation}",
            description="Completed and failed shipment investigations",
        )
        self.duration = meter.create_histogram(
            "picochain.agent.investigation.duration",
            unit="s",
            description="End-to-end shipment investigation duration",
        )
        self.tokens = meter.create_counter(
            "picochain.llm.tokens",
            unit="{token}",
            description="LLM tokens consumed by shipment investigations",
        )
        self.estimated_cost = meter.create_counter(
            "picochain.llm.estimated_cost",
            unit="USD",
            description="Estimated LLM cost for shipment investigations",
        )

    def record_success(
        self,
        duration_seconds: float,
        model: str,
        agent_version: str,
        prompt_version: str,
        input_tokens: int,
        output_tokens: int,
        estimated_cost: float,
    ) -> None:
        attributes = self._attributes(model, agent_version, prompt_version, "success")
        self.investigations.add(1, attributes)
        self.duration.record(duration_seconds, attributes)
        self.tokens.add(input_tokens, {**attributes, "gen_ai.token.type": "input"})
        self.tokens.add(output_tokens, {**attributes, "gen_ai.token.type": "output"})
        self.estimated_cost.add(estimated_cost, attributes)

    def record_failure(
        self,
        duration_seconds: float,
        model: str,
        agent_version: str,
        prompt_version: str,
        error_type: str,
    ) -> None:
        attributes = {
            **self._attributes(model, agent_version, prompt_version, "failure"),
            "error.type": error_type,
        }
        self.investigations.add(1, attributes)
        self.duration.record(duration_seconds, attributes)

    @staticmethod
    def _attributes(
        model: str,
        agent_version: str,
        prompt_version: str,
        outcome: str,
    ) -> dict[str, str]:
        return {
            "gen_ai.request.model": model,
            "picochain.agent.version": agent_version,
            "picochain.prompt.version": prompt_version,
            "outcome": outcome,
        }
