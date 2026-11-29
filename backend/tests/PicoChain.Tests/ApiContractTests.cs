using System.Net;
using System.Net.Http.Headers;
using System.Text;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using PicoChain.Api.Authentication;
using PicoChain.Application.Approvals;
using PicoChain.Application.Agents;

namespace PicoChain.Tests;

public sealed class ApiContractTests : IClassFixture<PicoChainApiFactory>
{
    private readonly HttpClient client;

    public ApiContractTests(PicoChainApiFactory factory)
    {
        client = factory.WithWebHostBuilder(builder => builder.ConfigureLogging(logging => logging.ClearProviders())).CreateClient();
    }

    [Fact]
    public async Task Shipment_list_returns_json()
    {
        using var response = await client.GetAsync("/api/v1/shipments");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("application/json; charset=utf-8", response.Content.Headers.ContentType?.ToString());
    }

    [Fact]
    public async Task Pending_approvals_returns_json()
    {
        using var response = await client.GetAsync("/api/v1/approvals/pending");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("application/json; charset=utf-8", response.Content.Headers.ContentType?.ToString());
    }

    [Fact]
    public async Task Development_token_endpoint_is_not_mapped_in_testing_environment()
    {
        using var request = new StringContent(
            """{"userName":"test-manager","role":"Manager"}""",
            Encoding.UTF8,
            "application/json");

        using var response = await client.PostAsync("/auth/dev-token", request);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Internal_agent_gateway_rejects_requests_without_service_token()
    {
        using var isolatedFactory = new PicoChainApiFactory();
        using var testClient = isolatedFactory.CreateClient();

        using var contextResponse = await testClient.GetAsync(
            $"/internal/agent-gateway/shipments/{Guid.NewGuid()}/context");
        using var recommendationRequest = new StringContent(
            $$"""
            {
              "agentTaskId": "{{Guid.NewGuid()}}",
              "actionType": "CarrierContact",
              "parametersJson": "{}",
              "evidenceSummary": "Test evidence"
            }
            """,
            Encoding.UTF8,
            "application/json");
        using var recommendationResponse = await testClient.PostAsync(
            "/internal/agent-gateway/recommendations",
            recommendationRequest);

        Assert.Equal(HttpStatusCode.Unauthorized, contextResponse.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, recommendationResponse.StatusCode);
    }

    [Fact]
    public async Task Internal_agent_gateway_rejects_an_invalid_service_token()
    {
        using var isolatedFactory = new PicoChainApiFactory();
        using var testClient = isolatedFactory.CreateClient();
        testClient.DefaultRequestHeaders.Add(
            AgentGatewayAuthenticationHandler.HeaderName,
            "incorrect-agent-gateway-token");

        using var response = await testClient.GetAsync(
            $"/internal/agent-gateway/shipments/{Guid.NewGuid()}/context");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Internal_agent_gateway_accepts_the_configured_service_token()
    {
        using var isolatedFactory = new PicoChainApiFactory();
        using var testClient = isolatedFactory.CreateClient();
        testClient.DefaultRequestHeaders.Add(
            AgentGatewayAuthenticationHandler.HeaderName,
            TestAuthTokenFactory.AgentGatewayToken);

        using var response = await testClient.GetAsync(
            $"/internal/agent-gateway/shipments/{Guid.NewGuid()}/context");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Approval_routes_record_the_authenticated_manager_as_actor()
    {
        var approvalService = new CapturingApprovalService();
        using var isolatedFactory = new PicoChainApiFactory();
        using var testClient = isolatedFactory.WithWebHostBuilder(builder =>
            builder.ConfigureTestServices(services =>
                services.AddSingleton<IApprovalService>(approvalService))).CreateClient();
        testClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            TestAuthTokenFactory.Create("manager-jane", "Manager"));

        using var approveResponse = await testClient.PostAsync(
            $"/api/v1/approvals/{Guid.NewGuid()}/approve",
            content: null);
        using var rejectResponse = await testClient.PostAsync(
            $"/api/v1/approvals/{Guid.NewGuid()}/reject",
            content: null);

        Assert.Equal(HttpStatusCode.OK, approveResponse.StatusCode);
        Assert.Equal(HttpStatusCode.OK, rejectResponse.StatusCode);
        Assert.Equal(new[] { "manager-jane", "manager-jane" }, approvalService.Actors);
    }

    [Fact]
    public async Task Action_execution_records_the_authenticated_manager_as_actor()
    {
        var executionService = new CapturingActionExecutionService();
        using var isolatedFactory = new PicoChainApiFactory();
        using var testClient = isolatedFactory.WithWebHostBuilder(builder =>
            builder.ConfigureTestServices(services =>
                services.AddSingleton<IActionExecutionService>(executionService))).CreateClient();
        testClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            TestAuthTokenFactory.Create("manager-jane", "Manager"));

        using var response = await testClient.PostAsync(
            $"/api/v1/action-proposals/{Guid.NewGuid()}/execute",
            content: null);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("manager-jane", executionService.Actor);
    }

    [Fact]
    public async Task Monitoring_summary_includes_evaluation_metrics()
    {
        using var response = await client.GetAsync("/api/v1/monitoring/summary");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var body = System.Text.Json.JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(0, body.RootElement.GetProperty("evaluationCount").GetInt32());
        Assert.Equal(0, body.RootElement.GetProperty("evaluationPassRate").GetDouble());
        Assert.Equal(0, body.RootElement.GetProperty("averageEvaluationScore").GetDouble());
        Assert.Equal(0, body.RootElement.GetProperty("totalInputTokens").GetInt64());
        Assert.Equal(0, body.RootElement.GetProperty("totalOutputTokens").GetInt64());
        Assert.Equal(0, body.RootElement.GetProperty("estimatedAiCost").GetDouble());
        Assert.Equal(0, body.RootElement.GetProperty("agentTasksLast24Hours").GetInt32());
        Assert.Equal(0, body.RootElement.GetProperty("failedAgentTasksLast24Hours").GetInt32());
        Assert.Equal(0, body.RootElement.GetProperty("averageAgentTaskDurationMsLast24Hours").GetDouble());
        Assert.Empty(body.RootElement.GetProperty("alerts").EnumerateArray());
    }

    [Fact]
    public async Task Evaluation_dataset_is_proxied_and_persisted_as_a_batch()
    {
        var firstTaskId = Guid.NewGuid();
        var secondTaskId = Guid.NewGuid();
        var aiResponse = $$"""
            {
              "results": [
                {
                  "evaluationId": "{{Guid.NewGuid()}}",
                  "agentTaskId": "{{firstTaskId}}",
                  "scenarioId": "traffic-delay",
                  "evaluatorType": "deterministic",
                  "scores": { "grounding": 1.0 },
                  "overallScore": 1.0,
                  "passed": true,
                  "failureReasons": [],
                  "agentVersion": "agent-v2",
                  "promptVersion": "prompt-v2",
                  "modelIdentifier": "model-test",
                  "inputTokens": 12,
                  "outputTokens": 4,
                  "estimatedCost": 0.001
                },
                {
                  "evaluationId": "{{Guid.NewGuid()}}",
                  "agentTaskId": "{{secondTaskId}}",
                  "scenarioId": "carrier-not-collected",
                  "evaluatorType": "deterministic",
                  "scores": { "grounding": 0.5 },
                  "overallScore": 0.5,
                  "passed": false,
                  "failureReasons": ["Missing evidence"],
                  "agentVersion": "agent-v2",
                  "promptVersion": "prompt-v2",
                  "modelIdentifier": "model-test",
                  "inputTokens": 9,
                  "outputTokens": 3,
                  "estimatedCost": 0.0008
                }
              ],
              "comparison": { "count": 2, "average_score": 0.75, "pass_rate": 0.5 }
            }
            """;
        using var isolatedFactory = new PicoChainApiFactory();
        var testClient = isolatedFactory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
            services.AddHttpClient("ai-service")
                .ConfigurePrimaryHttpMessageHandler(() => new StubHttpMessageHandler(aiResponse))))
            .CreateClient();
        using var request = new StringContent(
            $$"""
            [
              { "agentTaskId": "{{firstTaskId}}", "scenarioId": "traffic-delay", "result": {} },
              { "agentTaskId": "{{secondTaskId}}", "scenarioId": "carrier-not-collected", "result": {} }
            ]
            """,
            Encoding.UTF8,
            "application/json");

        using var response = await testClient.PostAsync("/api/v1/evaluations/dataset", request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var resultBody = System.Text.Json.JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(2, resultBody.RootElement.GetProperty("results").GetArrayLength());

        using var historyResponse = await testClient.GetAsync("/api/v1/evaluations");
        using var history = System.Text.Json.JsonDocument.Parse(await historyResponse.Content.ReadAsStringAsync());
        var records = history.RootElement.EnumerateArray().ToArray();
        Assert.Contains(records, item => item.GetProperty("agentTaskId").GetGuid() == firstTaskId);
        Assert.Contains(records, item => item.GetProperty("agentTaskId").GetGuid() == secondTaskId);
    }

    [Fact]
    public async Task Order_review_creates_a_tracked_read_only_agent_task()
    {
        var orderId = Guid.NewGuid();
        var taskId = Guid.NewGuid();
        var task = new AgentTaskCreatedResult(Guid.NewGuid(), taskId, "Order Agent", "Created");
        var context = new OrderReviewAgentContext(
            orderId,
            "ORD-2001",
            "Validated",
            "Northwind",
            [],
            [new OrderReviewAgentItem(Guid.NewGuid(), "Thermal Packaging", "TP-01", 2)]);
        var aiResponse = $$"""
            {
              "orderId": "{{orderId}}",
              "orderNumber": "ORD-2001",
              "status": "Validated",
              "customerName": "Northwind",
              "validationPassed": true,
              "validationErrors": [],
              "findings": ["The order passed backend validation."],
              "evidence": ["status=Validated"],
              "recommendedNextStep": "Confirm inventory before fulfillment.",
              "inventoryChecked": false,
              "agentVersion": "order-agent-test",
              "promptVersion": "order-review-test",
              "modelIdentifier": "openai:gpt-test",
              "inputTokens": 10,
              "outputTokens": 5,
              "estimatedCost": 0.001
            }
            """;
        var lifecycle = new StubAgentTaskLifecycleService();
        using var isolatedFactory = new PicoChainApiFactory();
        var testClient = isolatedFactory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.AddSingleton<IAgentTaskService>(new StubAgentTaskService(task));
            services.AddSingleton<IAgentExecutionGateway>(new StubAgentExecutionGateway(context));
            services.AddSingleton<IAgentTaskLifecycleService>(lifecycle);
            services.AddHttpClient("ai-service")
                .ConfigurePrimaryHttpMessageHandler(() => new StubHttpMessageHandler(aiResponse));
        })).CreateClient();

        testClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            TestAuthTokenFactory.Create("test-operator", "Operator"));
        using var request = new StringContent(
            $$"""{"orderId":"{{orderId}}","correlationId":"order-review-contract-test"}""",
            Encoding.UTF8,
            "application/json");

        using var response = await testClient.PostAsync("/api/v1/copilot/review-order", request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var result = System.Text.Json.JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(taskId, result.RootElement.GetProperty("agentTaskId").GetGuid());
        Assert.Equal(orderId, result.RootElement.GetProperty("review").GetProperty("orderId").GetGuid());
        Assert.False(result.RootElement.GetProperty("review").GetProperty("inventoryChecked").GetBoolean());
        Assert.True(lifecycle.Started);
        Assert.True(lifecycle.Completed);
    }

    [Fact]
    public async Task Integration_analysis_is_manager_authorized_and_tracks_the_agent_task()
    {
        var taskId = Guid.NewGuid();
        var task = new AgentTaskCreatedResult(Guid.NewGuid(), taskId, "Integration Agent", "Created");
        var aiResponse = """
            {
              "integrationName": "Northwind Partner",
              "targetResource": "Order",
              "mappings": [
                {
                  "sourcePath": "order_no",
                  "targetField": "orderNumber",
                  "transformations": [{ "operation": "trim", "arguments": {} }],
                  "confidence": 0.95,
                  "rationale": "Partner field contains the order number."
                }
              ],
              "validationRules": [],
              "testCases": [],
              "findings": [],
              "redactedValueCount": 1,
              "agentVersion": "integration-agent-test",
              "promptVersion": "integration-prompt-test",
              "modelIdentifier": "openai:gpt-test",
              "inputTokens": 20,
              "outputTokens": 10,
              "estimatedCost": 0.001
            }
            """;
        var lifecycle = new StubAgentTaskLifecycleService();
        using var isolatedFactory = new PicoChainApiFactory();
        var testClient = isolatedFactory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.AddSingleton<IAgentTaskService>(new StubAgentTaskService(task));
            services.AddSingleton<IAgentTaskLifecycleService>(lifecycle);
            services.AddHttpClient("ai-service")
                .ConfigurePrimaryHttpMessageHandler(() => new StubHttpMessageHandler(aiResponse));
        })).CreateClient();

        testClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            TestAuthTokenFactory.Create("test-manager", "Manager"));
        using var request = new StringContent(
            """
            {
              "integrationName": "Northwind Partner",
              "targetResource": "Order",
              "correlationId": "integration-contract-test",
              "apiSpecification": {
                "openapi": "3.0.3",
                "paths": { "/orders": { "post": {} } }
              },
              "samplePayloads": [{ "order_no": "ORD-1" }]
            }
            """,
            Encoding.UTF8,
            "application/json");

        using var response = await testClient.PostAsync("/api/v1/copilot/analyze-integration", request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var result = System.Text.Json.JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(taskId, result.RootElement.GetProperty("agentTaskId").GetGuid());
        Assert.Equal(
            "orderNumber",
            result.RootElement.GetProperty("analysis").GetProperty("mappings")[0].GetProperty("targetField").GetString());
        Assert.True(lifecycle.Started);
        Assert.True(lifecycle.Completed);
    }

    [Fact]
    public async Task Integration_analysis_rejects_operator_role()
    {
        using var isolatedFactory = new PicoChainApiFactory();
        var testClient = isolatedFactory.CreateClient();
        testClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            TestAuthTokenFactory.Create("test-operator", "Operator"));
        using var request = new StringContent("{}", Encoding.UTF8, "application/json");

        using var response = await testClient.PostAsync("/api/v1/copilot/analyze-integration", request);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    private sealed class StubHttpMessageHandler(string content) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(content, Encoding.UTF8, "application/json")
            });
    }

    private sealed class CapturingApprovalService : IApprovalService
    {
        public List<string> Actors { get; } = [];

        public Task<ApprovalDecisionResult?> ApproveAsync(
            Guid approvalRequestId,
            string actor,
            CancellationToken cancellationToken = default)
        {
            Actors.Add(actor);
            return Task.FromResult<ApprovalDecisionResult?>(
                new ApprovalDecisionResult(approvalRequestId, Guid.NewGuid(), "Approved", "Approved"));
        }

        public Task<ApprovalDecisionResult?> RejectAsync(
            Guid approvalRequestId,
            string actor,
            CancellationToken cancellationToken = default)
        {
            Actors.Add(actor);
            return Task.FromResult<ApprovalDecisionResult?>(
                new ApprovalDecisionResult(approvalRequestId, Guid.NewGuid(), "Rejected", "Rejected"));
        }
    }

    private sealed class CapturingActionExecutionService : IActionExecutionService
    {
        public string? Actor { get; private set; }

        public Task<ExecuteActionResult?> ExecuteAsync(
            Guid proposalId,
            string actor,
            CancellationToken cancellationToken = default)
        {
            Actor = actor;
            return Task.FromResult<ExecuteActionResult?>(
                new ExecuteActionResult(proposalId, Guid.NewGuid(), "InTransit", "Executed"));
        }
    }

    private sealed class StubAgentTaskService(AgentTaskCreatedResult result) : IAgentTaskService
    {
        public Task<AgentTaskCreatedResult> CreateShipmentInvestigationAsync(
            Guid shipmentId,
            string correlationId,
            string? traceId,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(result);

        public Task<AgentTaskCreatedResult> CreateOrderReviewAsync(
            Guid orderId,
            string correlationId,
            string? traceId,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(result);

        public Task<AgentTaskCreatedResult> CreateIntegrationAnalysisAsync(
            string integrationName,
            string correlationId,
            string? traceId,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(result);
    }

    private sealed class StubAgentExecutionGateway(OrderReviewAgentContext context) : IAgentExecutionGateway
    {
        public Task<ShipmentAgentContext?> GetShipmentContextAsync(
            Guid shipmentId,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<ShipmentAgentContext?>(null);

        public Task<OrderReviewAgentContext?> GetOrderReviewContextAsync(
            Guid orderId,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<OrderReviewAgentContext?>(context.OrderId == orderId ? context : null);

        public Task<ActionProposalResult?> SubmitRecommendationAsync(
            AgentRecommendation recommendation,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<ActionProposalResult?>(null);
    }

    private sealed class StubAgentTaskLifecycleService : IAgentTaskLifecycleService
    {
        public bool Started { get; private set; }
        public bool Completed { get; private set; }

        public Task<bool> StartAsync(Guid agentTaskId, CancellationToken cancellationToken = default)
        {
            Started = true;
            return Task.FromResult(true);
        }

        public Task<bool> CompleteAsync(Guid agentTaskId, CancellationToken cancellationToken = default)
        {
            Completed = true;
            return Task.FromResult(true);
        }

        public Task<bool> FailAsync(
            Guid agentTaskId,
            string reason,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(true);
    }
}
