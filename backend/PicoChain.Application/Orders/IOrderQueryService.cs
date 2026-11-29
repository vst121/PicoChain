namespace PicoChain.Application.Orders;

public sealed record OrderListItem(Guid Id, string OrderNumber, Guid CustomerId, string CustomerName, string Status, int ItemCount);
/// <summary>Represents a line item in an order response.</summary>
public sealed record OrderItemDetails(Guid Id, Guid ProductId, int Quantity);
/// <summary>Represents an order and its line items.</summary>
public sealed record OrderDetails(Guid Id, string OrderNumber, Guid CustomerId, string CustomerName, string Status, IReadOnlyList<OrderItemDetails> Items);

public interface IOrderQueryService
{
    Task<IReadOnlyList<OrderListItem>> ListAsync(CancellationToken cancellationToken = default);
    Task<OrderDetails?> GetAsync(Guid orderId, CancellationToken cancellationToken = default);
}

/// <summary>Contains a product and quantity for an order line.</summary>
public sealed record CreateOrderItemRequest(Guid ProductId, int Quantity);
/// <summary>Contains an order and its line items for creation.</summary>
public sealed record CreateOrderRequest(string OrderNumber, Guid CustomerId, IReadOnlyList<CreateOrderItemRequest> Items);
/// <summary>Reports the persisted order status and any validation findings.</summary>
public sealed record CreateOrderResult(Guid OrderId, string Status, IReadOnlyList<string> ValidationErrors);
/// <summary>Reports the result of order validation.</summary>
public sealed record OrderValidationResult(Guid OrderId, string Status, IReadOnlyList<string> Errors);

public interface IOrderCommandService
{
    Task<CreateOrderResult> CreateAsync(CreateOrderRequest request, CancellationToken cancellationToken = default);
    Task<OrderValidationResult?> ValidateAsync(Guid orderId, CancellationToken cancellationToken = default);
}
