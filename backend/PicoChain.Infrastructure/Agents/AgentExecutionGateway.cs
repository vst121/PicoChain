using Microsoft.EntityFrameworkCore;
using PicoChain.Application.Agents;
using PicoChain.Domain.Entities;
using PicoChain.Infrastructure.Persistence;

namespace PicoChain.Infrastructure.Agents;

public sealed class AgentExecutionGateway(PicoChainDbContext dbContext) : IAgentExecutionGateway
{
    public async Task<ShipmentAgentContext?> GetShipmentContextAsync(Guid shipmentId, CancellationToken cancellationToken = default)
    {
        var shipment = await dbContext.Shipments.AsNoTracking()
            .Include(item => item.Events)
            .SingleOrDefaultAsync(item => item.Id == shipmentId, cancellationToken);

        if (shipment is null)
        {
            return null;
        }

        var order = await dbContext.Orders.AsNoTracking()
            .Include(item => item.Items)
            .SingleOrDefaultAsync(item => item.Id == shipment.OrderId, cancellationToken);
        var customer = order is null
            ? null
            : await dbContext.Customers.AsNoTracking()
                .SingleOrDefaultAsync(item => item.Id == order.CustomerId, cancellationToken);
        var carrier = await dbContext.Carriers.AsNoTracking()
            .SingleOrDefaultAsync(item => item.Id == shipment.CarrierId, cancellationToken);
        var productIds = order?.Items.Select(item => item.ProductId).Distinct().ToArray() ?? Array.Empty<Guid>();
        var products = await dbContext.Products.AsNoTracking()
            .Where(item => productIds.Contains(item.Id))
            .ToDictionaryAsync(item => item.Id, cancellationToken);
        var orderItems = order?.Items.Select(item =>
        {
            products.TryGetValue(item.ProductId, out var product);
            return new ShipmentContextOrderItem(
                item.ProductId,
                product?.Name ?? "Unknown product",
                product?.Sku ?? "Unknown SKU",
                item.Quantity);
        }).ToArray() ?? Array.Empty<ShipmentContextOrderItem>();

        return new ShipmentAgentContext(
            shipment.Id,
            shipment.ShipmentNumber,
            shipment.Status.ToString(),
            shipment.OrderId,
            order?.OrderNumber ?? "Unknown order",
            order?.Status.ToString() ?? "Unknown",
            customer?.Name ?? "Unknown customer",
            shipment.CarrierId,
            carrier?.Name ?? "Unknown carrier",
            orderItems,
            shipment.Events.Select(item => new ShipmentContextEvent(item.EventType, item.OccurredAt, item.Description)).ToList());
    }

    public async Task<OrderReviewAgentContext?> GetOrderReviewContextAsync(
        Guid orderId,
        CancellationToken cancellationToken = default)
    {
        var order = await dbContext.Orders.AsNoTracking()
            .Include(item => item.Items)
            .SingleOrDefaultAsync(item => item.Id == orderId, cancellationToken);
        if (order is null)
        {
            return null;
        }

        var customer = await dbContext.Customers.AsNoTracking()
            .SingleOrDefaultAsync(item => item.Id == order.CustomerId, cancellationToken);
        var productIds = order.Items.Select(item => item.ProductId).Distinct().ToArray();
        var products = await dbContext.Products.AsNoTracking()
            .Where(item => productIds.Contains(item.Id))
            .ToDictionaryAsync(item => item.Id, cancellationToken);
        var validationOrder = new Order
        {
            OrderNumber = order.OrderNumber,
            CustomerId = order.CustomerId
        };
        foreach (var item in order.Items)
        {
            validationOrder.Items.Add(item);
        }

        var validationErrors = validationOrder.Validate(customer is not null, products.Keys.ToHashSet());
        var items = order.Items.Select(item =>
        {
            products.TryGetValue(item.ProductId, out var product);
            return new OrderReviewAgentItem(
                item.ProductId,
                product?.Name ?? "Unknown product",
                product?.Sku ?? "Unknown SKU",
                item.Quantity);
        }).ToArray();

        return new OrderReviewAgentContext(
            order.Id,
            order.OrderNumber,
            order.Status.ToString(),
            customer?.Name ?? "Unknown customer",
            validationErrors,
            items);
    }

    public async Task<ActionProposalResult?> SubmitRecommendationAsync(
        AgentRecommendation recommendation,
        CancellationToken cancellationToken = default)
    {
        var agentTaskExists = await dbContext.AgentTasks.AnyAsync(item => item.Id == recommendation.AgentTaskId, cancellationToken);
        if (!agentTaskExists)
        {
            return null;
        }

        var proposal = new ActionProposal
        {
            AgentTaskId = recommendation.AgentTaskId,
            ActionType = recommendation.ActionType,
            ParametersJson = recommendation.ParametersJson,
            EvidenceSummary = recommendation.EvidenceSummary
        };
        var approval = new ApprovalRequest
        {
            ActionProposalId = proposal.Id,
            RequestedBy = "agent-service"
        };

        dbContext.ActionProposals.Add(proposal);
        dbContext.ApprovalRequests.Add(approval);
        dbContext.AuditRecords.Add(new AuditRecord
        {
            Action = "ActionProposalCreated",
            EntityType = nameof(ActionProposal),
            EntityId = proposal.Id,
            Actor = "agent-service",
            DetailsJson = $"{{\"agentTaskId\":\"{recommendation.AgentTaskId}\"}}"
        });
        await dbContext.SaveChangesAsync(cancellationToken);

        return new ActionProposalResult(proposal.Id, approval.Id, proposal.Status.ToString());
    }
}
