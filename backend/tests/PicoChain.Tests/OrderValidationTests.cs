using Microsoft.EntityFrameworkCore;
using PicoChain.Application.Agents;
using PicoChain.Application.Orders;
using PicoChain.Domain.Entities;
using PicoChain.Infrastructure.Agents;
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

    [Fact]
    public async Task Order_review_context_includes_authoritative_validation_without_mutating_the_order()
    {
        var options = new DbContextOptionsBuilder<PicoChainDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        await using var db = new PicoChainDbContext(options);
        var customer = new Customer { CustomerNumber = "CUS-REVIEW", Name = "Review Customer" };
        var product = new Product { Sku = "SKU-REVIEW", Name = "Review Product" };
        var validOrder = new Order { OrderNumber = "ORD-REVIEW", CustomerId = customer.Id };
        validOrder.Items.Add(new OrderItem
        {
            OrderId = validOrder.Id,
            ProductId = product.Id,
            Quantity = 2
        });
        var incompleteOrder = new Order { OrderNumber = "ORD-EMPTY", CustomerId = customer.Id };
        db.Customers.Add(customer);
        db.Products.Add(product);
        db.Orders.AddRange(validOrder, incompleteOrder);
        await db.SaveChangesAsync();

        var gateway = new AgentExecutionGateway(db);
        var validContext = await gateway.GetOrderReviewContextAsync(validOrder.Id);
        var incompleteContext = await gateway.GetOrderReviewContextAsync(incompleteOrder.Id);

        Assert.NotNull(validContext);
        Assert.Equal("Received", validContext.Status);
        Assert.Empty(validContext.ValidationErrors);
        Assert.Equal("Review Product", Assert.Single(validContext.Items).ProductName);
        Assert.NotNull(incompleteContext);
        Assert.Contains(incompleteContext.ValidationErrors, error => error.Contains("at least one item"));
        Assert.Equal("Received", (await db.Orders.AsNoTracking().SingleAsync(item => item.Id == incompleteOrder.Id)).Status.ToString());
    }

    [Fact]
    public async Task Order_review_task_is_tracked_and_audited()
    {
        var options = new DbContextOptionsBuilder<PicoChainDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        await using var db = new PicoChainDbContext(options);
        var order = new Order { OrderNumber = "ORD-TASK", CustomerId = Guid.NewGuid() };
        db.Orders.Add(order);
        await db.SaveChangesAsync();

        var result = await new AgentTaskService(db)
            .CreateOrderReviewAsync(order.Id, "order-review-correlation", "trace-test");

        var agentTask = await db.AgentTasks.SingleAsync(item => item.Id == result.AgentTaskId);
        var audit = await db.AuditRecords.SingleAsync(item => item.EntityId == result.AgentTaskId);
        Assert.Equal("Order Agent", agentTask.AgentName);
        Assert.Equal("OrderReview", agentTask.TaskType);
        Assert.Equal("order-review-correlation", audit.CorrelationId);
        Assert.Contains(order.Id.ToString(), audit.DetailsJson);
    }

    [Fact]
    public async Task Integration_analysis_task_is_tracked_and_audited()
    {
        var options = new DbContextOptionsBuilder<PicoChainDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        await using var db = new PicoChainDbContext(options);

        var result = await new AgentTaskService(db)
            .CreateIntegrationAnalysisAsync("Northwind Partner", "integration-correlation", "trace-test");

        var agentTask = await db.AgentTasks.SingleAsync(item => item.Id == result.AgentTaskId);
        var audit = await db.AuditRecords.SingleAsync(item => item.EntityId == result.AgentTaskId);
        Assert.Equal("Integration Agent", agentTask.AgentName);
        Assert.Equal("IntegrationAnalysis", agentTask.TaskType);
        Assert.Equal("integration-correlation", audit.CorrelationId);
        Assert.Contains("Northwind Partner", audit.DetailsJson);
    }
}
