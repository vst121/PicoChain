import asyncio
import base64
import logging
from contextlib import asynccontextmanager

import httpx
from fastapi import FastAPI, HTTPException
from opentelemetry import trace
from opentelemetry.exporter.otlp.proto.grpc.trace_exporter import OTLPSpanExporter
from opentelemetry.exporter.otlp.proto.http.trace_exporter import (
    OTLPSpanExporter as OtlpHttpSpanExporter,
)
from opentelemetry.instrumentation.fastapi import FastAPIInstrumentor
from opentelemetry.instrumentation.httpx import HTTPXClientInstrumentor
from opentelemetry.sdk.resources import Resource
from opentelemetry.sdk.trace import TracerProvider
from opentelemetry.sdk.trace.export import BatchSpanProcessor
from pydantic_ai import Agent

from app.evaluation.dataset_runner import evaluate_dataset
from app.evaluation.reviews import HumanReview
from app.models.evaluation import EvaluationRequest
from app.models.investigation import InvestigationRequest
from app.services.evaluator import compare_evaluations, evaluate_investigation
from app.services.event_consumer import consume_shipment_delays
from app.services.investigator import ShipmentInvestigator
from app.services.orchestrator import Orchestrator
from app.services.settings import settings
from app.tools.action_tools import ActionProposalTool

consumer_task: asyncio.Task | None = None
logger = logging.getLogger(__name__)


@asynccontextmanager
async def lifespan(_: FastAPI):
    global consumer_task
    stop_event = asyncio.Event()
    consumer_task = asyncio.create_task(consume_shipment_delays(settings, stop_event))
    try:
        yield
    finally:
        stop_event.set()
        consumer_task.cancel()
        try:
            await consumer_task
        except asyncio.CancelledError:
            pass


app = FastAPI(title="PicoChain AI Service", version="0.1.0", lifespan=lifespan)
provider = TracerProvider(resource=Resource.create({"service.name": "picochain-ai-service"}))
if settings.otlp_endpoint:
    provider.add_span_processor(BatchSpanProcessor(OTLPSpanExporter(endpoint=settings.otlp_endpoint, insecure=True)))
trace.set_tracer_provider(provider)
if settings.langfuse_public_key and settings.langfuse_secret_key:
    auth = base64.b64encode(
        f"{settings.langfuse_public_key}:{settings.langfuse_secret_key}".encode()
    ).decode()
    provider.add_span_processor(BatchSpanProcessor(OtlpHttpSpanExporter(
        endpoint=f"{settings.langfuse_host.rstrip('/')}/api/public/otel/v1/traces",
        headers={
            "Authorization": f"Basic {auth}",
            "x-langfuse-ingestion-version": "4",
        },
    )))
if settings.llm_provider != "none":
    Agent.instrument_all()
FastAPIInstrumentor.instrument_app(app)
HTTPXClientInstrumentor().instrument()
investigator = ShipmentInvestigator(settings)
orchestrator = Orchestrator(investigator)
action_tool = ActionProposalTool(settings.backend_url)


@app.get("/health")
async def health() -> dict[str, str]:
    return {"status": "ok", "service": "picochain-ai-service"}


@app.post("/api/v1/investigations", status_code=202)
async def investigate(request: InvestigationRequest) -> dict[str, object]:
    request_span = trace.get_current_span()
    request_span.set_attribute("picochain.correlation_id", request.correlation_id)
    request_span.set_attribute("langfuse.trace.metadata.correlation_id", request.correlation_id)
    request_span.set_attribute("langfuse.trace.name", "shipment-investigation")
    request_span.set_attribute("picochain.shipment_id", str(request.shipment_id))
    if request.agent_task_id:
        request_span.set_attribute("picochain.agent_task_id", str(request.agent_task_id))
    try:
        result = await orchestrator.investigate_shipment_delay(request.shipment_id)
    except httpx.HTTPError as error:
        raise HTTPException(status_code=502, detail="Backend context tool unavailable") from error
    except RuntimeError as error:
        raise HTTPException(status_code=503, detail=str(error)) from error
    except NotImplementedError as error:
        raise HTTPException(status_code=501, detail=str(error)) from error
    response = result.model_dump(mode="json")
    if request.agent_task_id:
        proposal = await action_tool.submit_investigation_recommendation(
            request.agent_task_id,
            request.shipment_id,
            result,
        )
        response["proposalId"] = proposal.get("proposalId")
        response["approvalRequestId"] = proposal.get("approvalRequestId")
    return response


@app.post("/api/v1/evaluations", status_code=200)
async def evaluate(request: EvaluationRequest) -> dict[str, object]:
    return evaluate_investigation(request).model_dump(mode="json", by_alias=True)


@app.post("/api/v1/evaluations/compare", status_code=200)
async def compare(requests: list[EvaluationRequest]) -> dict[str, object]:
    results = [evaluate_investigation(item) for item in requests]
    return compare_evaluations(results)


@app.post("/api/v1/evaluations/dataset", status_code=200)
async def evaluate_scenarios(requests: list[EvaluationRequest]) -> dict[str, object]:
    results = evaluate_dataset(requests)
    return {
        "results": [result.model_dump(mode="json", by_alias=True) for result in results],
        "comparison": compare_evaluations(results),
    }


@app.post("/api/v1/reviews", status_code=201)
async def create_review(review: HumanReview) -> dict[str, object]:
    return review.model_dump(mode="json")
