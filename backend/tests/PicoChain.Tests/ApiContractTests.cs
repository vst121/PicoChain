using System.Net;
using System.Text;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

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
}
