using System.Text.Json;
using System.Diagnostics;
using Microsoft.EntityFrameworkCore;
using PicoChain.Application.Approvals;
using PicoChain.Domain.Entities;
using PicoChain.Infrastructure.Persistence;

namespace PicoChain.Infrastructure.Approvals;

public sealed class ActionExecutionService(PicoChainDbContext dbContext) : IActionExecutionService
{
    public async Task<ExecuteActionResult?> ExecuteAsync(Guid proposalId, string actor, CancellationToken cancellationToken = default)
    {
        var proposal = await dbContext.ActionProposals.SingleOrDefaultAsync(item => item.Id == proposalId, cancellationToken);
        if (proposal is null || proposal.Status != ActionProposalStatus.Approved) return null;

        var jsonOptions = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        Guid shipmentId;
        string? newStatus = null;
        string actionDescription;
        string eventType;
        switch (proposal.ActionType)
        {
            case "UpdateShipmentStatus":
            {
                var parameters = JsonSerializer.Deserialize<UpdateShipmentStatusParameters>(proposal.ParametersJson, jsonOptions)
                    ?? throw new InvalidOperationException("Action parameters are invalid.");
                shipmentId = parameters.ShipmentId;
                if (!Enum.TryParse<ShipmentStatus>(parameters.NewStatus, true, out var parsedStatus))
                {
                    throw new InvalidOperationException($"Unknown shipment status: {parameters.NewStatus}.");
                }

                newStatus = parsedStatus.ToString();
                actionDescription = $"Shipment status updated to {newStatus} after approved agent recommendation.";
                eventType = "ShipmentStatusUpdated";
                break;
            }
            case "CarrierContact":
            {
                var parameters = JsonSerializer.Deserialize<CarrierContactParameters>(proposal.ParametersJson, jsonOptions)
                    ?? throw new InvalidOperationException("Action parameters are invalid.");
                shipmentId = parameters.ShipmentId;
                actionDescription = parameters.RecommendedAction;
                eventType = "CarrierContactRequested";
                break;
            }
            default:
                throw new InvalidOperationException($"Unsupported action type: {proposal.ActionType}.");
        }

        var shipment = await dbContext.Shipments.SingleOrDefaultAsync(item => item.Id == shipmentId, cancellationToken);
        if (shipment is null) return null;

        if (newStatus is not null && Enum.TryParse<ShipmentStatus>(newStatus, true, out var status))
        {
            switch (status)
            {
                case ShipmentStatus.InTransit: shipment.MarkInTransit(); break;
                case ShipmentStatus.Delivered: shipment.MarkDelivered(); break;
                case ShipmentStatus.Delayed: shipment.MarkDelayed(); break;
                default: throw new InvalidOperationException($"Unsupported target shipment status: {status}.");
            }
        }

        proposal.Execute();
        dbContext.ShipmentEvents.Add(new ShipmentEvent
        {
            ShipmentId = shipment.Id,
            EventType = eventType,
            OccurredAt = DateTimeOffset.UtcNow,
            Description = actionDescription
        });
        var agentTask = await dbContext.AgentTasks.AsNoTracking()
            .SingleOrDefaultAsync(item => item.Id == proposal.AgentTaskId, cancellationToken);
        dbContext.AuditRecords.Add(new AuditRecord
        {
            Action = "ApprovedActionExecuted",
            EntityType = nameof(ActionProposal),
            EntityId = proposal.Id,
            Actor = actor,
            CorrelationId = agentTask?.CorrelationId,
            DetailsJson = JsonSerializer.Serialize(new { shipmentId = shipment.Id, newStatus, actionType = proposal.ActionType })
        });
        dbContext.OutboxMessages.Add(new Domain.Events.OutboxMessage
        {
            EventType = $"{eventType}.v1",
            CorrelationId = agentTask?.CorrelationId ?? proposal.Id.ToString("N"),
            TraceParent = Activity.Current?.Id ?? agentTask?.TraceId,
            Payload = JsonSerializer.Serialize(new
            {
                EventId = Guid.NewGuid(),
                ShipmentId = shipment.Id,
                ShipmentNumber = shipment.ShipmentNumber,
                Status = shipment.Status.ToString(),
                ActionType = proposal.ActionType,
                OccurredAt = DateTimeOffset.UtcNow
            })
        });
        await dbContext.SaveChangesAsync(cancellationToken);
        return new ExecuteActionResult(proposal.Id, shipment.Id, shipment.Status.ToString(), proposal.Status.ToString());
    }

    private sealed record UpdateShipmentStatusParameters(Guid ShipmentId, string NewStatus);
    private sealed record CarrierContactParameters(Guid ShipmentId, string RecommendedAction);
}
