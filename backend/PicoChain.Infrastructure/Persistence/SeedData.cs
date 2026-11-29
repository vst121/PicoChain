using Microsoft.EntityFrameworkCore;
using PicoChain.Domain.Entities;

namespace PicoChain.Infrastructure.Persistence;

public static class SeedData
{
    public static async Task ApplyAsync(PicoChainDbContext dbContext, CancellationToken cancellationToken = default)
    {
        if (await dbContext.Customers.AnyAsync(cancellationToken))
        {
            return;
        }

        var customers = new[]
        {
            new Customer { CustomerNumber = "CUS-1001", Name = "Northwind Retail", Email = "operations@northwind.example" },
            new Customer { CustomerNumber = "CUS-1002", Name = "Contoso Manufacturing", Email = "supply@contoso.example" },
            new Customer { CustomerNumber = "CUS-1003", Name = "Fabrikam Stores", Email = "logistics@fabrikam.example" }
        };
        var carriers = new[]
        {
            new Carrier { CarrierCode = "DHL", Name = "DHL Freight" },
            new Carrier { CarrierCode = "UPS", Name = "UPS Supply Chain Solutions" },
            new Carrier { CarrierCode = "FDX", Name = "FedEx Logistics" }
        };
        var products = new[]
        {
            new Product { Sku = "SKU-1001", Name = "Industrial Sensor" },
            new Product { Sku = "SKU-1002", Name = "Control Module" },
            new Product { Sku = "SKU-1003", Name = "Retail Display Unit" }
        };
        var orders = new[]
        {
            new Order { OrderNumber = "ORD-1001", CustomerId = customers[0].Id },
            new Order { OrderNumber = "ORD-1002", CustomerId = customers[1].Id },
            new Order { OrderNumber = "ORD-1003", CustomerId = customers[2].Id },
            new Order { OrderNumber = "ORD-1004", CustomerId = customers[1].Id }
        };
        orders[0].Items.Add(new OrderItem { OrderId = orders[0].Id, ProductId = products[0].Id, Quantity = 4 });
        orders[0].Validate(true, new HashSet<Guid> { products[0].Id });
        orders[1].Items.Add(new OrderItem { OrderId = orders[1].Id, ProductId = products[1].Id, Quantity = 2 });
        orders[1].Validate(true, new HashSet<Guid> { products[1].Id });
        orders[2].Items.Add(new OrderItem { OrderId = orders[2].Id, ProductId = products[2].Id, Quantity = 12 });
        orders[2].Validate(true, new HashSet<Guid> { products[2].Id });
        orders[3].Validate(true, new HashSet<Guid>());

        var shipments = new[]
        {
            new Shipment { ShipmentNumber = "SHP-1001", OrderId = orders[0].Id, CarrierId = carriers[0].Id },
            new Shipment { ShipmentNumber = "SHP-1002", OrderId = orders[1].Id, CarrierId = carriers[1].Id },
            new Shipment { ShipmentNumber = "SHP-1003", OrderId = orders[2].Id, CarrierId = carriers[2].Id },
            new Shipment { ShipmentNumber = "SHP-1004", OrderId = orders[0].Id, CarrierId = carriers[1].Id }
        };
        shipments[0].MarkDelayed();
        shipments[0].Events.Add(new ShipmentEvent
        {
            ShipmentId = shipments[0].Id,
            EventType = "ShipmentDelayed",
            OccurredAt = DateTimeOffset.UtcNow.AddHours(-6),
            Description = "Carrier reported an unexpected regional traffic disruption."
        });
        shipments[0].Events.Add(new ShipmentEvent
        {
            ShipmentId = shipments[0].Id,
            EventType = "CarrierScan",
            OccurredAt = DateTimeOffset.UtcNow.AddHours(-8),
            Description = "Shipment accepted at regional carrier facility."
        });
        shipments[1].Events.Add(new ShipmentEvent
        {
            ShipmentId = shipments[1].Id,
            EventType = "LabelCreated",
            OccurredAt = DateTimeOffset.UtcNow.AddHours(-18),
            Description = "Shipping label created; no carrier collection scan has been received."
        });
        shipments[2].MarkInTransit();
        shipments[2].MarkDelivered();
        shipments[2].Events.Add(new ShipmentEvent
        {
            ShipmentId = shipments[2].Id,
            EventType = "Delivered",
            OccurredAt = DateTimeOffset.UtcNow.AddHours(-3),
            Description = "Carrier marked delivered; proof-of-delivery attachment is missing."
        });
        shipments[3].MarkDelayed();
        shipments[3].Events.Add(new ShipmentEvent
        {
            ShipmentId = shipments[3].Id,
            EventType = "Delivered",
            OccurredAt = DateTimeOffset.UtcNow.AddHours(-5),
            Description = "Carrier feed reported delivery."
        });
        shipments[3].Events.Add(new ShipmentEvent
        {
            ShipmentId = shipments[3].Id,
            EventType = "Exception",
            OccurredAt = DateTimeOffset.UtcNow.AddHours(-2),
            Description = "Warehouse reported the shipment was still in transit."
        });

        dbContext.AddRange(customers);
        dbContext.AddRange(carriers);
        dbContext.AddRange(products);
        dbContext.AddRange(orders);
        dbContext.AddRange(shipments);
        await dbContext.SaveChangesAsync(cancellationToken);
    }
}
