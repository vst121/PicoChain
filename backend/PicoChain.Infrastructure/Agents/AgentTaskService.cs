using Microsoft.EntityFrameworkCore;
using PicoChain.Application.Agents;
using PicoChain.Domain.Entities;
using PicoChain.Infrastructure.Persistence;

namespace PicoChain.Infrastructure.Agents;

public sealed class AgentTaskService(PicoChainDbContext dbContext) : IAgentTaskService
{
    public async Task<AgentTaskCreatedResult> CreateShipmentInvestigationAsync(
        Guid shipmentId,
        string correlationId,
        string? traceId,
        CancellationToken cancellationToken = default)
    {
        var shipmentExists = await dbContext.Shipments
            .AnyAsync(item => item.Id == shipmentId, cancellationToken);

        if (!shipmentExists)
        {
            throw new InvalidOperationException($"Shipment {shipmentId} was not found.");
        }

        var operationalTask = new OperationalTask
        {
            TaskType = "ShipmentDelayInvestigation",
            Description = $"Investigate delayed shipment {shipmentId}"
        };
        var agentTask = new AgentTask
        {
            OperationalTaskId = operationalTask.Id,
            AgentName = "Orchestrator",
            TaskType = "ShipmentDelayInvestigation",
            CorrelationId = correlationId,
            TraceId = traceId
        };

        dbContext.OperationalTasks.Add(operationalTask);
        dbContext.AgentTasks.Add(agentTask);
        dbContext.AuditRecords.Add(new AuditRecord
        {
            Action = "AgentTaskCreated",
            EntityType = nameof(AgentTask),
            EntityId = agentTask.Id,
            CorrelationId = correlationId,
            Actor = "system",
            DetailsJson = $"{{\"shipmentId\":\"{shipmentId}\"}}"
        });

        await dbContext.SaveChangesAsync(cancellationToken);

        return new AgentTaskCreatedResult(
            operationalTask.Id,
            agentTask.Id,
            agentTask.AgentName,
            agentTask.Status.ToString());
    }

    public async Task<AgentTaskCreatedResult> CreateOrderReviewAsync(
        Guid orderId,
        string correlationId,
        string? traceId,
        CancellationToken cancellationToken = default)
    {
        var orderExists = await dbContext.Orders
            .AnyAsync(item => item.Id == orderId, cancellationToken);

        if (!orderExists)
        {
            throw new InvalidOperationException($"Order {orderId} was not found.");
        }

        var operationalTask = new OperationalTask
        {
            TaskType = "OrderReview",
            Description = $"Review order {orderId}"
        };
        var agentTask = new AgentTask
        {
            OperationalTaskId = operationalTask.Id,
            AgentName = "Order Agent",
            TaskType = "OrderReview",
            CorrelationId = correlationId,
            TraceId = traceId
        };

        dbContext.OperationalTasks.Add(operationalTask);
        dbContext.AgentTasks.Add(agentTask);
        dbContext.AuditRecords.Add(new AuditRecord
        {
            Action = "AgentTaskCreated",
            EntityType = nameof(AgentTask),
            EntityId = agentTask.Id,
            CorrelationId = correlationId,
            Actor = "system",
            DetailsJson = System.Text.Json.JsonSerializer.Serialize(new { orderId })
        });

        await dbContext.SaveChangesAsync(cancellationToken);

        return new AgentTaskCreatedResult(
            operationalTask.Id,
            agentTask.Id,
            agentTask.AgentName,
            agentTask.Status.ToString());
    }

    public async Task<AgentTaskCreatedResult> CreateIntegrationAnalysisAsync(
        string integrationName,
        string correlationId,
        string? traceId,
        CancellationToken cancellationToken = default)
    {
        var operationalTask = new OperationalTask
        {
            TaskType = "IntegrationAnalysis",
            Description = $"Analyze integration {integrationName}"
        };
        var agentTask = new AgentTask
        {
            OperationalTaskId = operationalTask.Id,
            AgentName = "Integration Agent",
            TaskType = "IntegrationAnalysis",
            CorrelationId = correlationId,
            TraceId = traceId
        };

        dbContext.OperationalTasks.Add(operationalTask);
        dbContext.AgentTasks.Add(agentTask);
        dbContext.AuditRecords.Add(new AuditRecord
        {
            Action = "AgentTaskCreated",
            EntityType = nameof(AgentTask),
            EntityId = agentTask.Id,
            CorrelationId = correlationId,
            Actor = "system",
            DetailsJson = System.Text.Json.JsonSerializer.Serialize(new { integrationName })
        });

        await dbContext.SaveChangesAsync(cancellationToken);

        return new AgentTaskCreatedResult(
            operationalTask.Id,
            agentTask.Id,
            agentTask.AgentName,
            agentTask.Status.ToString());
    }
}
