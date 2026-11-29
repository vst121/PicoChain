using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using PicoChain.Domain.Entities;
using PicoChain.Domain.Events;
using PicoChain.Infrastructure.Monitoring;
using PicoChain.Infrastructure.Persistence;

namespace PicoChain.Tests;

public sealed class MonitoringQueryServiceTests
{
    [Fact]
    public async Task Summary_exposes_a_valid_configured_signoz_dashboard()
    {
        var options = new DbContextOptionsBuilder<PicoChainDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        await using var dbContext = new PicoChainDbContext(options);
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["OpenTelemetry:SigNozDashboardUrl"] = "https://signoz.example.com"
            })
            .Build();
        var service = new MonitoringQueryService(dbContext, configuration);

        var summary = await service.GetSummaryAsync();

        Assert.Equal("https://signoz.example.com", summary.SigNozDashboardUrl);
    }

    [Fact]
    public async Task Summary_reports_recent_failures_latency_and_quality_alerts()
    {
        var options = new DbContextOptionsBuilder<PicoChainDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        await using var dbContext = new PicoChainDbContext(options);
        var createdAt = DateTimeOffset.UtcNow.AddMinutes(-10);

        for (var index = 0; index < 5; index++)
        {
            var task = new AgentTask
            {
                AgentName = "shipment-agent",
                TaskType = "shipment-investigation",
                CreatedAt = createdAt
            };
            task.Start();
            if (index < 2)
                task.Fail();
            else
                task.Complete();
            dbContext.AgentTasks.Add(task);
        }

        for (var index = 0; index < 6; index++)
        {
            dbContext.OutboxMessages.Add(new OutboxMessage
            {
                EventType = "ShipmentDelayed.v1",
                Payload = "{}"
            });
        }

        for (var index = 0; index < 5; index++)
        {
            dbContext.EvaluationRecords.Add(new EvaluationRecord
            {
                AgentTaskId = Guid.NewGuid(),
                ScenarioId = "traffic-delay",
                EvaluatorType = "deterministic",
                ScoresJson = "{}",
                Passed = false,
                FailureReasonsJson = "[]"
            });
        }

        await dbContext.SaveChangesAsync();
        var configuration = new ConfigurationBuilder().Build();
        var service = new MonitoringQueryService(dbContext, configuration);

        var summary = await service.GetSummaryAsync();

        Assert.Equal(5, summary.AgentTasksLast24Hours);
        Assert.Equal(2, summary.FailedAgentTasksLast24Hours);
        Assert.True(summary.AverageAgentTaskDurationMsLast24Hours >= 30_000);
        Assert.Contains(summary.Alerts, item => item.Code == "outbox-backlog");
        Assert.Contains(summary.Alerts, item => item.Code == "agent-task-failures");
        Assert.Contains(summary.Alerts, item => item.Code == "agent-task-latency");
        Assert.Contains(summary.Alerts, item => item.Code == "evaluation-quality");
    }
}
