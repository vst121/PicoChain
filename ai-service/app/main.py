import asyncio
import atexit
import base64
import logging
from contextlib import asynccontextmanager

import httpx
from fastapi import FastAPI, HTTPException
from opentelemetry import metrics, trace
from opentelemetry._logs import set_logger_provider
from opentelemetry.exporter.otlp.proto.grpc._log_exporter import OTLPLogExporter
from opentelemetry.exporter.otlp.proto.grpc.metric_exporter import OTLPMetricExporter
from opentelemetry.exporter.otlp.proto.grpc.trace_exporter import OTLPSpanExporter
from opentelemetry.exporter.otlp.proto.http.trace_exporter import (
    OTLPSpanExporter as OtlpHttpSpanExporter,
)
from opentelemetry.instrumentation.fastapi import FastAPIInstrumentor
from opentelemetry.instrumentation.httpx import HTTPXClientInstrumentor
from opentelemetry.sdk._logs import LoggerProvider, LoggingHandler
from opentelemetry.sdk._logs.export import BatchLogRecordProcessor
from opentelemetry.sdk.metrics import MeterProvider
from opentelemetry.sdk.metrics.export import PeriodicExportingMetricReader
from opentelemetry.sdk.resources import Resource
from opentelemetry.sdk.trace import TracerProvider
from opentelemetry.sdk.trace.export import BatchSpanProcessor
from pydantic_ai import Agent

from app.evaluation.dataset_runner import evaluate_dataset
from app.evaluation.reviews import HumanReview
from app.models.evaluation import EvaluationRequest
from app.models.investigation import InvestigationRequest
from app.models.integration_analysis import IntegrationAnalysisRequest
from app.models.order_review import OrderReviewRequest
from app.services.evaluator import compare_evaluations, evaluate_investigation
from app.services.event_consumer import consume_shipment_delays
from app.services.integration_agent import IntegrationAgent
from app.services.investigator import ShipmentInvestigator
from app.services.orchestrator import Orchestrator
from app.services.order_agent import OrderAgent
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
resource = Resource.create({"service.name": "picochain-ai-service"})
otlp_endpoints = list(dict.fromkeys(
    endpoint.strip().rstrip("/")
    for endpoint in (settings.otlp_endpoint, settings.signoz_otlp_endpoint)
    if endpoint and endpoint.strip()
))
provider = TracerProvider(resource=resource)
for endpoint in otlp_endpoints:
    provider.add_span_processor(
        BatchSpanProcessor(OTLPSpanExporter(endpoint=endpoint, insecure=True))
    )
trace.set_tracer_provider(provider)
meter_provider = MeterProvider(
    resource=resource,
    metric_readers=[
        PeriodicExportingMetricReader(
            OTLPMetricExporter(endpoint=endpoint, insecure=True)
        )
        for endpoint in otlp_endpoints
    ],
)
metrics.set_meter_provider(meter_provider)
atexit.register(meter_provider.shutdown)
if otlp_endpoints:
    logger_provider = LoggerProvider(resource=resource)
    for endpoint in otlp_endpoints:
        logger_provider.add_log_record_processor(
            BatchLogRecordProcessor(OTLPLogExporter(endpoint=endpoint, insecure=True))
        )
    set_logger_provider(logger_provider)
    root_logger = logging.getLogger()
    root_logger.setLevel(logging.INFO)
    root_logger.addHandler(LoggingHandler(level=logging.INFO, logger_provider=logger_provider))
    atexit.register(logger_provider.shutdown)
atexit.register(provider.shutdown)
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
FastAPIInstrumentor.instrument_app(app, meter_provider=meter_provider)
HTTPXClientInstrumentor().instrument(meter_provider=meter_provider)
investigator = ShipmentInvestigator(settings)
order_agent = OrderAgent(settings)
integration_agent = IntegrationAgent(settings)
orchestrator = Orchestrator(investigator)
action_tool = ActionProposalTool(settings.backend_url, settings.agent_gateway_token)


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


@app.post("/api/v1/order-reviews", status_code=200)
async def review_order(request: OrderReviewRequest) -> dict[str, object]:
    span = trace.get_current_span()
    span.set_attribute("picochain.correlation_id", request.correlation_id)
    span.set_attribute("picochain.order_id", str(request.order_id))
    span.set_attribute("picochain.agent_task_id", str(request.agent_task_id))
    try:
        result = await order_agent.review(request)
    except ValueError as error:
        raise HTTPException(status_code=400, detail=str(error)) from error
    except RuntimeError as error:
        raise HTTPException(status_code=503, detail=str(error)) from error
    return result.model_dump(mode="json", by_alias=True)


@app.post("/api/v1/integration-analyses", status_code=200)
async def analyze_integration(request: IntegrationAnalysisRequest) -> dict[str, object]:
    span = trace.get_current_span()
    span.set_attribute("picochain.correlation_id", request.correlation_id)
    span.set_attribute("picochain.agent_task_id", str(request.agent_task_id))
    span.set_attribute("picochain.integration.name", request.integration_name)
    span.set_attribute("picochain.integration.target_resource", request.target_resource)
    try:
        result = await integration_agent.analyze(request)
    except ValueError as error:
        raise HTTPException(status_code=502, detail="Integration Agent produced an unsupported mapping.") from error
    except RuntimeError as error:
        raise HTTPException(status_code=503, detail=str(error)) from error
    return result.model_dump(mode="json", by_alias=True)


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
