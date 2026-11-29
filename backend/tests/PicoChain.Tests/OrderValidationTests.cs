using Microsoft.EntityFrameworkCore;
using PicoChain.Application.Orders;
using PicoChain.Domain.Entities;
using PicoChain.Infrastructure.Orders;
using PicoChain.Infrastructure.Persistence;

namespace PicoChain.Tests;

public sealed class OrderValidationTests
{
    [Fact]
    public async Task Validation_sets_incomplete_for_missing_items_and_accepts_valid_order()
    {
        var options = new DbContextOptionsBuilder<PicoChainDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        await using var db = new PicoChainDbContext(options);
        var customer = new Customer { CustomerNumber = "CUS-TEST", Name = "Test Customer" };
        var product = new Product { Sku = "SKU-TEST", Name = "Test Product" };
        var validOrder = new Order { OrderNumber = "ORD-VALID", CustomerId = customer.Id };
        validOrder.Items.Add(new OrderItem
        {
            OrderId = validOrder.Id,
            ProductId = product.Id,
            Quantity = 2
        });
        var incompleteOrder = new Order { OrderNumber = "ORD-INCOMPLETE", CustomerId = customer.Id };
        db.Customers.Add(customer);
        db.Products.Add(product);
        db.Orders.AddRange(validOrder, incompleteOrder);
        await db.SaveChangesAsync();

        var service = new OrderCommandService(db);
        var valid = await service.ValidateAsync(validOrder.Id);
        var incomplete = await service.ValidateAsync(incompleteOrder.Id);

        Assert.NotNull(valid);
        Assert.Equal("Validated", valid.Status);
        Assert.Empty(valid.Errors);
        Assert.NotNull(incomplete);
        Assert.Equal("Incomplete", incomplete.Status);
        Assert.Contains(incomplete.Errors, error => error.Contains("at least one item"));

        var created = await service.CreateAsync(new CreateOrderRequest(
            "ORD-CREATED",
            customer.Id,
            [new CreateOrderItemRequest(product.Id, 3)]));
        Assert.Equal("Validated", created.Status);
        Assert.Empty(created.ValidationErrors);
    }
}
