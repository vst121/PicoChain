using System.Net;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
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
}
