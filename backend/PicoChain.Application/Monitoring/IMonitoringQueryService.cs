namespace PicoChain.Application.Monitoring;

public sealed record MonitoringSummary(
    int ShipmentCount,
    int DelayedShipmentCount,
    int RunningAgentTaskCount,
    int PendingApprovalCount,
    int PendingOutboxCount,
    int EvaluationCount,
    double EvaluationPassRate,
    double AverageEvaluationScore,
    long TotalInputTokens,
    long TotalOutputTokens,
    double EstimatedAiCost,
    int AgentTasksLast24Hours,
    int FailedAgentTasksLast24Hours,
    double AverageAgentTaskDurationMsLast24Hours,
    IReadOnlyList<MonitoringAlert> Alerts,
    string? LangfuseUrl,
    string? SigNozDashboardUrl,
    DateTimeOffset GeneratedAt);

public sealed record MonitoringAlert(string Code, string Severity, string Title, string Message);

public interface IMonitoringQueryService
{
    Task<MonitoringSummary> GetSummaryAsync(CancellationToken cancellationToken = default);
}
