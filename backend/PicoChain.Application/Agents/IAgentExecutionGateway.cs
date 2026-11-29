namespace PicoChain.Application.Agents;

public sealed record ShipmentAgentContext(
    Guid ShipmentId,
    string ShipmentNumber,
    string ShipmentStatus,
    Guid OrderId,
    string OrderNumber,
    string OrderStatus,
    string CustomerName,
    Guid CarrierId,
    string CarrierName,
    IReadOnlyList<ShipmentContextOrderItem> OrderItems,
    IReadOnlyList<ShipmentContextEvent> Events);

public sealed record ShipmentContextOrderItem(Guid ProductId, string ProductName, string ProductSku, int Quantity);
public sealed record ShipmentContextEvent(string Type, DateTimeOffset OccurredAt, string Description);
public sealed record OrderReviewAgentContext(
    Guid OrderId,
    string OrderNumber,
    string Status,
    string CustomerName,
    IReadOnlyList<string> ValidationErrors,
    IReadOnlyList<OrderReviewAgentItem> Items);
public sealed record OrderReviewAgentItem(Guid ProductId, string ProductName, string ProductSku, int Quantity);

public sealed record AgentRecommendation(
    Guid AgentTaskId,
    string ActionType,
    string ParametersJson,
    string EvidenceSummary);

public sealed record ActionProposalResult(Guid ProposalId, Guid ApprovalRequestId, string Status);

public interface IAgentExecutionGateway
{
    Task<ShipmentAgentContext?> GetShipmentContextAsync(Guid shipmentId, CancellationToken cancellationToken = default);
    Task<OrderReviewAgentContext?> GetOrderReviewContextAsync(Guid orderId, CancellationToken cancellationToken = default);
    Task<ActionProposalResult?> SubmitRecommendationAsync(AgentRecommendation recommendation, CancellationToken cancellationToken = default);
}
