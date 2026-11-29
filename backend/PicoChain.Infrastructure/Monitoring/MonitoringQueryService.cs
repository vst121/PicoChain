using Microsoft.EntityFrameworkCore;
using PicoChain.Application.Monitoring;
using PicoChain.Domain.Entities;
using PicoChain.Infrastructure.Persistence;

namespace PicoChain.Infrastructure.Monitoring;

public sealed class MonitoringQueryService(PicoChainDbContext dbContext) : IMonitoringQueryService
{
    public async Task<MonitoringSummary> GetSummaryAsync(CancellationToken cancellationToken = default)
    {
        var evaluationCount = await dbContext.EvaluationRecords.CountAsync(cancellationToken);
        var passedEvaluationCount = await dbContext.EvaluationRecords.CountAsync(item => item.Passed, cancellationToken);

        return new(
            await dbContext.Shipments.CountAsync(cancellationToken),
            await dbContext.Shipments.CountAsync(item => item.Status == ShipmentStatus.Delayed, cancellationToken),
            await dbContext.AgentTasks.CountAsync(item => item.Status == AgentTaskStatus.Running, cancellationToken),
            await dbContext.ApprovalRequests.CountAsync(item => item.Status == ApprovalRequestStatus.Pending, cancellationToken),
            await dbContext.OutboxMessages.CountAsync(item => item.PublishedAt == null, cancellationToken),
            evaluationCount,
            evaluationCount == 0 ? 0 : (double)passedEvaluationCount / evaluationCount,
            evaluationCount == 0 ? 0 : await dbContext.EvaluationRecords.AverageAsync(item => item.OverallScore, cancellationToken),
            await dbContext.EvaluationRecords.SumAsync(item => (long)item.InputTokens, cancellationToken),
            await dbContext.EvaluationRecords.SumAsync(item => (long)item.OutputTokens, cancellationToken),
            await dbContext.EvaluationRecords.SumAsync(item => item.EstimatedCost, cancellationToken),
            DateTimeOffset.UtcNow);
    }
}
