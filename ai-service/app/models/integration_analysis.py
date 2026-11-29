import json
from typing import Any, Literal
from uuid import UUID

from pydantic import BaseModel, ConfigDict, Field, model_validator


def _to_camel(value: str) -> str:
    first, *rest = value.split("_")
    return first + "".join(part.capitalize() for part in rest)


class IntegrationAnalysisRequest(BaseModel):
    model_config = ConfigDict(alias_generator=_to_camel, populate_by_name=True)

    integration_name: str = Field(min_length=1, max_length=100)
    target_resource: Literal["Order", "Shipment"]
    correlation_id: str = Field(min_length=1, max_length=128)
    agent_task_id: UUID
    api_specification: dict[str, Any]
    sample_payloads: list[dict[str, Any]] = Field(min_length=1, max_length=5)

    @model_validator(mode="after")
    def validate_documents(self) -> "IntegrationAnalysisRequest":
        openapi_version = self.api_specification.get("openapi")
        paths = self.api_specification.get("paths")
        if not isinstance(openapi_version, str) or not openapi_version.startswith("3."):
            raise ValueError("A JSON OpenAPI 3.x document is required.")
        if not isinstance(paths, dict) or not paths:
            raise ValueError("The OpenAPI document must contain at least one path.")
        if len(json.dumps(self.api_specification, ensure_ascii=False).encode("utf-8")) > 100_000:
            raise ValueError("The OpenAPI document must be no larger than 100 KB.")
        sample_size = len(json.dumps(self.sample_payloads, ensure_ascii=False).encode("utf-8"))
        if sample_size > 50_000:
            raise ValueError("Sample payloads must total no more than 50 KB.")
        return self


class TransformationStep(BaseModel):
    model_config = ConfigDict(alias_generator=_to_camel, populate_by_name=True)

    operation: Literal[
        "identity",
        "trim",
        "parse_uuid",
        "parse_integer",
        "parse_iso_datetime",
        "map_enum",
        "manual_review",
    ]
    arguments: dict[str, str] = Field(default_factory=dict)


class FieldMapping(BaseModel):
    model_config = ConfigDict(alias_generator=_to_camel, populate_by_name=True)

    source_path: str = Field(min_length=1, max_length=300)
    target_field: str = Field(min_length=1, max_length=100)
    transformations: list[TransformationStep] = Field(max_length=8)
    confidence: float = Field(ge=0, le=1)
    rationale: str = Field(min_length=1, max_length=1000)


class IntegrationValidationRule(BaseModel):
    model_config = ConfigDict(alias_generator=_to_camel, populate_by_name=True)

    source_path: str = Field(min_length=1, max_length=300)
    rule_type: Literal[
        "required",
        "uuid",
        "integer",
        "positive_integer",
        "iso_datetime",
        "enum",
        "manual_review",
    ]
    severity: Literal["error", "warning"]
    description: str = Field(min_length=1, max_length=1000)


class IntegrationTestCase(BaseModel):
    model_config = ConfigDict(alias_generator=_to_camel, populate_by_name=True)

    name: str = Field(min_length=1, max_length=200)
    payload: dict[str, Any]
    expected_valid: bool
    expected_findings: list[str] = Field(max_length=20)


class IntegrationAnalysisDraft(BaseModel):
    mappings: list[FieldMapping] = Field(max_length=50)
    validation_rules: list[IntegrationValidationRule] = Field(max_length=50)
    test_cases: list[IntegrationTestCase] = Field(max_length=20)
    findings: list[str] = Field(max_length=50)


class IntegrationAnalysisResult(BaseModel):
    model_config = ConfigDict(alias_generator=_to_camel, populate_by_name=True)

    integration_name: str
    target_resource: Literal["Order", "Shipment"]
    mappings: list[FieldMapping]
    validation_rules: list[IntegrationValidationRule]
    test_cases: list[IntegrationTestCase]
    findings: list[str]
    redacted_value_count: int
    agent_version: str
    prompt_version: str
    model_identifier: str
    input_tokens: int = 0
    output_tokens: int = 0
    estimated_cost: float = 0.0
