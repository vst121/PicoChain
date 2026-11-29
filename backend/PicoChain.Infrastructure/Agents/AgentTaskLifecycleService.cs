using System.Diagnostics;
using System.Diagnostics.Metrics;
using Microsoft.EntityFrameworkCore;
using PicoChain.Application.Agents;
using PicoChain.Domain.Entities;
using PicoChain.Infrastructure.Persistence;

namespace PicoChain.Infrastructure.Agents;

public sealed class AgentTaskLifecycleService(PicoChainDbContext dbContext) : IAgentTaskLifecycleService
{
    public const string MeterName = "PicoChain.AgentTasks";
    private static readonly Meter Meter = new(MeterName);
    private static readonly Counter<long> Transitions = Meter.CreateCounter<long>(
        "picochain.agent.task.transitions",
        unit: "{transition}");
    private static readonly Histogram<double> TaskDuration = Meter.CreateHistogram<double>(
        "picochain.agent.task.duration",
        unit: "s");

    public Task<bool> StartAsync(Guid agentTaskId, CancellationToken cancellationToken = default) =>
        TransitionAsync(agentTaskId, AgentTaskStatus.Running, null, cancellationToken);

    public Task<bool> CompleteAsync(Guid agentTaskId, CancellationToken cancellationToken = default) =>
        TransitionAsync(agentTaskId, AgentTaskStatus.Completed, null, cancellationToken);

    public Task<bool> FailAsync(Guid agentTaskId, string reason, CancellationToken cancellationToken = default) =>
        TransitionAsync(agentTaskId, AgentTaskStatus.Failed, reason, cancellationToken);

    private async Task<bool> TransitionAsync(
        Guid agentTaskId,
        AgentTaskStatus targetStatus,
        string? reason,
        CancellationToken cancellationToken)
    {
        var task = await dbContext.AgentTasks
            .SingleOrDefaultAsync(item => item.Id == agentTaskId, cancellationToken);

        if (task is null)
        {
            return false;
        }

        switch (targetStatus)
        {
            case AgentTaskStatus.Running:
                task.Start();
                break;
            case AgentTaskStatus.Completed:
                task.Complete();
                break;
            case AgentTaskStatus.Failed:
                task.Fail();
                break;
            default:
                throw new InvalidOperationException($"Unsupported lifecycle transition: {targetStatus}.");
        }

        dbContext.AuditRecords.Add(new AuditRecord
        {
            Action = $"AgentTask{targetStatus}",
            EntityType = nameof(AgentTask),
            EntityId = task.Id,
            CorrelationId = task.CorrelationId,
            Actor = "agent-service",
            DetailsJson = reason is null ? null : $"{{\"reason\":\"{reason.Replace("\"", "\\\"")}\"}}"
        });

        await dbContext.SaveChangesAsync(cancellationToken);
        var attributes = new TagList
        {
            { "picochain.task.type", task.TaskType },
            { "picochain.task.status", targetStatus.ToString().ToLowerInvariant() }
        };
        Transitions.Add(1, attributes);
        if (task.CompletedAt is { } completedAt)
        {
            TaskDuration.Record((completedAt - task.CreatedAt).TotalSeconds, attributes);
        }

        return true;
    }
}
