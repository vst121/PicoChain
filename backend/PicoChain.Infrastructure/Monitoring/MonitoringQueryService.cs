using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using PicoChain.Application.Monitoring;
using PicoChain.Domain.Entities;
using PicoChain.Infrastructure.Persistence;

namespace PicoChain.Infrastructure.Monitoring;

public sealed class MonitoringQueryService(
    PicoChainDbContext dbContext,
    IConfiguration configuration) : IMonitoringQueryService
{
    public async Task<MonitoringSummary> GetSummaryAsync(CancellationToken cancellationToken = default)
    {
        var evaluationCount = await dbContext.EvaluationRecords.CountAsync(cancellationToken);
        var passedEvaluationCount = await dbContext.EvaluationRecords.CountAsync(item => item.Passed, cancellationToken);
        var pendingOutboxCount = await dbContext.OutboxMessages.CountAsync(item => item.PublishedAt == null, cancellationToken);
        var recentTaskBoundary = DateTimeOffset.UtcNow.AddHours(-24);
        var recentTasks = await dbContext.AgentTasks.AsNoTracking()
            .Where(item => item.CreatedAt >= recentTaskBoundary)
            .Select(item => new { item.Status, item.CreatedAt, item.CompletedAt })
            .ToListAsync(cancellationToken);
        var completedTasks = recentTasks
            .Where(item => item.CompletedAt.HasValue)
            .ToArray();
        var failedTaskCount = recentTasks.Count(item => item.Status == AgentTaskStatus.Failed);
        var failureRate = completedTasks.Length == 0 ? 0 : (double)failedTaskCount / completedTasks.Length;
        var averageDurationMs = completedTasks.Length == 0
            ? 0
            : completedTasks.Average(item => (item.CompletedAt!.Value - item.CreatedAt).TotalMilliseconds);
        var minimumTasksForRateAlert = configuration.GetValue("Monitoring:MinimumTasksForRateAlert", 5);
        var minimumEvaluationsForQualityAlert = configuration.GetValue("Monitoring:MinimumEvaluationsForQualityAlert", 5);
        var maximumTaskFailureRate = configuration.GetValue("Monitoring:MaximumTaskFailureRate", 0.1);
        var minimumEvaluationPassRate = configuration.GetValue("Monitoring:MinimumEvaluationPassRate", 0.75);
        var maximumTaskDurationMs = configuration.GetValue("Monitoring:MaximumAverageTaskDurationMs", 30_000);
        var maximumPendingOutbox = configuration.GetValue("Monitoring:MaximumPendingOutboxMessages", 5);
        var evaluationPassRate = evaluationCount == 0 ? 0 : (double)passedEvaluationCount / evaluationCount;
        var alerts = new List<MonitoringAlert>();

        if (pendingOutboxCount > maximumPendingOutbox)
        {
            alerts.Add(new(
                "outbox-backlog",
                "warning",
                "Outbox backlog",
                $"{pendingOutboxCount} messages are waiting to be published."));
        }

        if (completedTasks.Length >= minimumTasksForRateAlert && failureRate >= maximumTaskFailureRate)
        {
            alerts.Add(new(
                "agent-task-failures",
                "critical",
                "Agent task failure rate",
                $"{failedTaskCount} of {completedTasks.Length} completed tasks failed in the last 24 hours."));
        }

        if (completedTasks.Length >= minimumTasksForRateAlert && averageDurationMs >= maximumTaskDurationMs)
        {
            alerts.Add(new(
                "agent-task-latency",
                "warning",
                "Agent task latency",
                $"Average task duration is {averageDurationMs:F0} ms over the last 24 hours."));
        }

        if (evaluationCount >= minimumEvaluationsForQualityAlert && evaluationPassRate < minimumEvaluationPassRate)
        {
            alerts.Add(new(
                "evaluation-quality",
                "warning",
                "Evaluation pass rate",
                $"Evaluation pass rate is {evaluationPassRate:P0}, below the configured {minimumEvaluationPassRate:P0} threshold."));
        }

        var langfuse = configuration.GetSection("Langfuse");
        var langfuseUrl = !string.IsNullOrWhiteSpace(langfuse["PublicKey"]) &&
            !string.IsNullOrWhiteSpace(langfuse["SecretKey"]) &&
            Uri.TryCreate(langfuse["Host"], UriKind.Absolute, out var host)
                ? host.ToString().TrimEnd('/')
                : null;
        var signozDashboardUrl = Uri.TryCreate(
            configuration["OpenTelemetry:SigNozDashboardUrl"],
            UriKind.Absolute,
            out var signozUri) &&
            signozUri.Scheme is "http" or "https"
                ? signozUri.ToString().TrimEnd('/')
                : null;

        return new(
            await dbContext.Shipments.CountAsync(cancellationToken),
            await dbContext.Shipments.CountAsync(item => item.Status == ShipmentStatus.Delayed, cancellationToken),
            await dbContext.AgentTasks.CountAsync(item => item.Status == AgentTaskStatus.Running, cancellationToken),
            await dbContext.ApprovalRequests.CountAsync(item => item.Status == ApprovalRequestStatus.Pending, cancellationToken),
            pendingOutboxCount,
            evaluationCount,
            evaluationPassRate,
            evaluationCount == 0 ? 0 : await dbContext.EvaluationRecords.AverageAsync(item => item.OverallScore, cancellationToken),
            await dbContext.EvaluationRecords.SumAsync(item => (long)item.InputTokens, cancellationToken),
            await dbContext.EvaluationRecords.SumAsync(item => (long)item.OutputTokens, cancellationToken),
            await dbContext.EvaluationRecords.SumAsync(item => item.EstimatedCost, cancellationToken),
            recentTasks.Count,
            failedTaskCount,
            averageDurationMs,
            alerts,
            langfuseUrl,
            signozDashboardUrl,
            DateTimeOffset.UtcNow);
    }
}
