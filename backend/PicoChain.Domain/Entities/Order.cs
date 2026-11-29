namespace PicoChain.Domain.Entities;

public enum OrderStatus { Received, Validated, Incomplete, Cancelled, Fulfilled }

public sealed class Order
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public required string OrderNumber { get; init; }
    public Guid CustomerId { get; init; }
    public OrderStatus Status { get; private set; } = OrderStatus.Received;
    public List<OrderItem> Items { get; } = [];

    public IReadOnlyList<string> Validate(bool customerExists, IReadOnlySet<Guid> productIds)
    {
        var failures = new List<string>();
        if (!customerExists)
        {
            failures.Add("Customer does not exist.");
        }

        if (Items.Count == 0)
        {
            failures.Add("Order must contain at least one item.");
        }

        foreach (var item in Items)
        {
            if (item.Quantity <= 0)
            {
                failures.Add($"Order item {item.Id} must have a positive quantity.");
            }

            if (!productIds.Contains(item.ProductId))
            {
                failures.Add($"Product {item.ProductId} does not exist.");
            }
        }

        if (failures.Count == 0)
        {
            Status = OrderStatus.Validated;
        }
        else
        {
            Status = OrderStatus.Incomplete;
        }

        return failures;
    }

    public void MarkIncomplete() => Status = OrderStatus.Incomplete;
}
