# PicoChain

**AI-Native Logistics Intelligence & Orchestration Platform**

PicoChain is an independent, AI-native logistics platform that uses specialized AI agents to investigate operational problems, analyze logistics data, recommend actions, and execute approved business workflows.

The project demonstrates production-oriented Agentic AI engineering combined with enterprise software architecture, event-driven systems, and end-to-end observability.

## Login Page

The login screen provides access to the local logistics workspace.

![PicoChain login page](docs/images/login-page.png)

## Core Capabilities

- **Logistics Management:** Customers, orders, shipments, carriers, and shipment events.
- **AI Investigation:** Identify shipment delays, investigate root causes, and generate evidence-based recommendations.
- **Agent Orchestration:** Coordinate specialized agents through controlled tools and workflows.
- **AI Copilot:** Interact conversationally with logistics operations.
- **Human-in-the-Loop:** Review, approve, or reject proposed business actions.
- **Event-Driven Processing:** Asynchronous workflows powered by RabbitMQ.
- **Observability:** Monitor application activity, distributed traces, agent executions, and system health.
- **AI Evaluation:** Measure agent accuracy, task completion, policy compliance, performance, and cost.

## Architecture & Technology Stack

| Component                     | Technology                                        |
| ----------------------------- | ------------------------------------------------- |
| Frontend                      | Angular 18, TypeScript, Angular Material, Signals |
| Backend                       | C#, .NET 10, ASP.NET Core                         |
| Database                      | PostgreSQL, Entity Framework Core                 |
| AI Service                    | Python, FastAPI, Pydantic AI                      |
| Messaging                     | RabbitMQ                                          |
| Real-time Updates             | Server-Sent Events (SSE)                          |
| Telemetry                     | OpenTelemetry                                     |
| Development Diagnostics       | .NET Aspire Dashboard                             |
| Application Monitoring        | SigNoz                                            |
| AI Observability & Evaluation | Langfuse                                          |
| Logging                       | OpenTelemetry Logs, JSON console                  |
| Infrastructure                | Docker Compose                                    |

## AI Agents

PicoChain is designed around four specialized agents:

- **Orchestrator Agent:** Coordinates tasks and delegates work.
- **Shipment Agent:** Investigates shipment issues and recommends resolutions.
- **Order Agent:** Reviews backend-authoritative order context, identifies inconsistencies, and recommends next steps without mutating business data.
- **Integration Agent:** Analyzes external integrations and generates mapping and validation definitions.

The shipment workflow uses the Orchestrator and Shipment Agents. Phase 7 adds the read-only Order Agent review and a manager-only Integration Studio.

On the Orders page, an Operator or Manager can request an AI review for an existing order. The backend supplies canonical order facts and validation findings; the Order Agent returns evidence and a recommended next step, but cannot create, validate, approve, or change orders. Inventory is not included in the review, so operators must use the backend validation workflow and confirm stock separately before fulfillment.

Managers can use Integration Studio to submit a JSON OpenAPI 3.x document and 1–5 partner sample payloads for analysis against the Order or Shipment canonical model. The API limits the specification to 100 KB and the samples to 50 KB total. Common personal and credential fields are redacted before model submission; OpenAPI servers, examples, defaults, and security definitions are omitted. The agent proposes field mappings, declarative transformations, validation rules, and data-only test cases. It does not fetch partner URLs, execute transformations, or change business data. A configured LLM provider is required; otherwise the analysis returns an explicit unavailable-provider response.

Shipment investigations rank relevant event evidence with local BM25-style retrieval and logistics-term expansion, without requiring an external vector database. The deterministic evaluator covers ten shipment scenarios. The ShipmentDelayed event consumer reconnects with capped exponential backoff (1–30 seconds) and its retry wait responds to shutdown.

## Primary Workflow

**AI-Powered Shipment Delay Investigation and Resolution**

1. A shipment delay event is received.
2. The backend publishes an event through RabbitMQ.
3. AI agents investigate the shipment using controlled tools.
4. The agent analyzes evidence and recommends a resolution.
5. The backend validates the proposed action.
6. A user reviews and approves the proposal.
7. The .NET backend executes and verifies the operation.
8. The result is recorded and communicated to the frontend.

## Architectural Principles

- The C# backend owns business state, rules, permissions, and execution.
- AI agents provide intelligence, not unrestricted business control.
- Agents access business capabilities through explicitly defined tools and APIs.
- Sensitive operations require appropriate authorization and human approval.
- Every important operation must be traceable, observable, and auditable.
- AI quality must be evaluated independently of successful execution.
- Frontend, backend, and AI service maintain independent architectural boundaries.

## Observability & Evaluation

OpenTelemetry traces cover API requests, RabbitMQ publishing/consumption, AI-service requests, Pydantic AI agent/model work, and backend tool calls. Docker Compose sends traces to the local Aspire Dashboard and, when configured, to Langfuse over OTLP/HTTP. Trace metadata includes correlation IDs, agent-task IDs, shipment IDs, model/prompt versions, and usage/cost data. The System Health page exposes recent task latency/failures, evaluation quality, threshold-based operational alerts, and links to the telemetry UIs.

Open the Aspire Dashboard at http://localhost:18888. It is an unauthenticated, local-development dashboard bound to loopback; do not expose it publicly. Backend and AI-service logs, traces, HTTP/runtime metrics, agent-task lifecycle, RabbitMQ publish counts/failures/latency, investigation duration/outcomes, token usage, and estimated AI costs are exported over OTLP to Aspire and optionally SigNoz; console logs remain available through `docker compose logs`. Open SigNoz at http://localhost:8080.

SigNoz runs separately from the application Compose stack. Its Foundry configuration is in `infrastructure/observability/signoz/casting.yaml`; install `foundryctl` using the [SigNoz Docker installation guide](https://signoz.io/docs/install/docker/) and start it from the repository root with `foundryctl cast -f infrastructure/observability/signoz/casting.yaml`. SigNoz needs at least 4 GB of memory and exposes OTLP on ports 4317/4318. On Windows, SigNoz currently recommends Docker Engine inside WSL 2 rather than Docker Desktop; run the application stack from the same WSL Docker Engine.

To send application telemetry to SigNoz, set `PICOCHAIN_SIGNOZ_OTLP_ENDPOINT` to `http://host.docker.internal:4317` before starting `docker compose up --build`. Set `PICOCHAIN_SIGNOZ_DASHBOARD_URL` to `http://localhost:8080` to show a SigNoz link in System Health. Leave the OTLP endpoint unset to export only to Aspire. Configure `PICOCHAIN_LANGFUSE_HOST`, `PICOCHAIN_LANGFUSE_PUBLIC_KEY`, and `PICOCHAIN_LANGFUSE_SECRET_KEY` for optional Langfuse traces; without keys, Langfuse export is disabled. Monitoring thresholds are in `backend/PicoChain.Api/appsettings.json`; the backend monitoring summary evaluates outbox backlog, task failure/latency, and evaluation quality thresholds for the System Health alert panel. SigNoz stores incoming telemetry; configure its dashboards and notification-backed alert rules in the SigNoz UI.

The Agent Control page doubles as the business Trace Explorer: search by task, trace, or correlation ID, then inspect the correlated audit activity. Aspire and SigNoz provide span-level views across services.

Evaluation batches can be sent through `POST /api/v1/evaluations/dataset` on the C# API. Supply a JSON array of task/scenario IDs and already-produced investigation results; the API proxies the batch to the AI evaluator and persists each returned evaluation. The Evaluation page reports agent-version and prompt-version comparisons separately, grouped by model. This deterministic evaluator scores captured results; it does not start new AI investigations or fabricate model outputs.

The objective is complete visibility from frontend requests and backend operations to agent execution, tool calls, and final business actions.

## Project Structure

```text
PicoChain/
├── backend/          # .NET application and domain
├── ai-service/       # Python agents and AI evaluation
├── frontend/         # Angular application
├── infrastructure/   # Docker and observability
├── docs/             # Architecture and project documentation
├── docker-compose.yml
└── README.md
```

## Development Roadmap

1. Foundation and infrastructure.
2. Logistics domain and backend APIs.
3. AI agent foundation.
4. Shipment investigation workflow.
5. Angular application and real-time updates.
6. Observability and AI evaluation.
7. Advanced agents and autonomous workflows.

## Project Objective

PicoChain is not simply a chatbot connected to a logistics database.

It demonstrates how specialized AI agents can investigate real business problems, collaborate through controlled tools, make evidence-based recommendations, and participate in enterprise workflows under explicit application governance.

**Build reliable software. Give AI meaningful capabilities. Keep business execution under control.**

## Enable real AI execution

```powershell
Copy-Item ai-service/.env.example ai-service/.env
# Edit ai-service/.env and set OPENAI_API_KEY.
cd ai-service
uv run uvicorn app.main:app --reload --port 8000
```

The frontend calls only the C# API. The C# API calls the AI service and remains the authority for action proposals, approvals, and business-state changes. Without provider credentials, the AI service fails explicitly instead of fabricating an investigation.
# PicoChain

AI-native logistics investigation and orchestration demo.

## Demo startup

Prerequisites:

- Docker Desktop with Compose
- An OpenAI-compatible API key for real agent execution

Start the complete local environment:

```powershell
$env:PICOCHAIN_LLM_PROVIDER = "openai"
$env:OPENAI_API_KEY = "your-key"
$env:PICOCHAIN_SIGNOZ_OTLP_ENDPOINT = "http://host.docker.internal:4317"
$env:PICOCHAIN_LANGFUSE_PUBLIC_KEY = "your-langfuse-public-key"
$env:PICOCHAIN_LANGFUSE_SECRET_KEY = "your-langfuse-secret-key"
docker compose up --build
```

Open:

- Frontend: http://localhost:4200
- Backend health: http://localhost:5000/health
- AI service health: http://localhost:8000/health
- RabbitMQ management: http://localhost:15672

Demo flow:

1. Open Shipments and mark a shipment delayed.
2. Open AI Copilot and investigate that shipment, or wait for the event-triggered workflow.
3. Review the evidence and recommendation in Approval Center.
4. Approve the proposal.
5. Verify the shipment status, agent task, audit record, and dashboard counters.

If no LLM provider is configured, the AI service runs in explicitly labelled development mode and real investigations return an unavailable-provider response.

Langfuse is optional. When its keys are configured, generation traces, prompt versions, token usage, model metadata, and estimated costs are sent to the configured Langfuse host.

The role-selectable `/auth/dev-token` endpoint is available only in the Development environment. Other environments must provide `Authentication__SigningKey` through environment-specific secret configuration; the key must be at least 32 bytes. No production signing-key fallback is provided.
