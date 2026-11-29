using Microsoft.EntityFrameworkCore;
using PicoChain.Application.Orders;
using PicoChain.Domain.Entities;
using PicoChain.Infrastructure.Persistence;

namespace PicoChain.Infrastructure.Orders;

public sealed class OrderCommandService(PicoChainDbContext dbContext) : IOrderCommandService
{
    public async Task<CreateOrderResult> CreateAsync(
        CreateOrderRequest request,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(request.OrderNumber))
        {
            throw new ArgumentException("Order number is required.", nameof(request));
        }

        var orderNumber = request.OrderNumber.Trim();
        if (await dbContext.Orders.AnyAsync(item => item.OrderNumber == orderNumber, cancellationToken))
        {
            throw new InvalidOperationException($"Order number {orderNumber} already exists.");
        }

        var order = new Order { OrderNumber = orderNumber, CustomerId = request.CustomerId };
        foreach (var item in request.Items ?? Array.Empty<CreateOrderItemRequest>())
        {
            order.Items.Add(new OrderItem
            {
                OrderId = order.Id,
                ProductId = item.ProductId,
                Quantity = item.Quantity
            });
        }

        var customerExists = await dbContext.Customers
            .AnyAsync(item => item.Id == order.CustomerId, cancellationToken);
        var productIds = order.Items.Select(item => item.ProductId).Distinct().ToArray();
        var existingProductIds = await dbContext.Products
            .Where(item => productIds.Contains(item.Id))
            .Select(item => item.Id)
            .ToListAsync(cancellationToken);
        var errors = order.Validate(customerExists, existingProductIds.ToHashSet());

        dbContext.Orders.Add(order);
        dbContext.AuditRecords.Add(new AuditRecord
        {
            Action = errors.Count == 0 ? "OrderReceived" : "OrderReceivedIncomplete",
            EntityType = nameof(Order),
            EntityId = order.Id,
            Actor = "api",
            DetailsJson = System.Text.Json.JsonSerializer.Serialize(new { errors })
        });
        await dbContext.SaveChangesAsync(cancellationToken);

        return new CreateOrderResult(order.Id, order.Status.ToString(), errors);
    }

    public async Task<OrderValidationResult?> ValidateAsync(
        Guid orderId,
        CancellationToken cancellationToken = default)
    {
        var order = await dbContext.Orders
            .Include(item => item.Items)
            .SingleOrDefaultAsync(item => item.Id == orderId, cancellationToken);
        if (order is null)
        {
            return null;
        }

        var customerExists = await dbContext.Customers
            .AnyAsync(item => item.Id == order.CustomerId, cancellationToken);
        var productIds = order.Items.Select(item => item.ProductId).Distinct().ToArray();
        var existingProductIds = await dbContext.Products
            .Where(item => productIds.Contains(item.Id))
            .Select(item => item.Id)
            .ToListAsync(cancellationToken);
        var errors = order.Validate(customerExists, existingProductIds.ToHashSet());

        dbContext.AuditRecords.Add(new AuditRecord
        {
            Action = errors.Count == 0 ? "OrderValidated" : "OrderValidationFailed",
            EntityType = nameof(Order),
            EntityId = order.Id,
            Actor = "system",
            DetailsJson = System.Text.Json.JsonSerializer.Serialize(new { errors })
        });
        await dbContext.SaveChangesAsync(cancellationToken);

        return new OrderValidationResult(order.Id, order.Status.ToString(), errors);
    }
}
