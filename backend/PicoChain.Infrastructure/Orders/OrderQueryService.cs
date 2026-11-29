using Microsoft.EntityFrameworkCore;
using PicoChain.Application.Orders;
using PicoChain.Infrastructure.Persistence;

namespace PicoChain.Infrastructure.Orders;

public sealed class OrderQueryService(PicoChainDbContext dbContext) : IOrderQueryService
{
    public async Task<IReadOnlyList<OrderListItem>> ListAsync(CancellationToken cancellationToken = default) =>
        await (from order in dbContext.Orders.AsNoTracking()
               join customer in dbContext.Customers.AsNoTracking() on order.CustomerId equals customer.Id
               orderby order.OrderNumber
               select new OrderListItem(
                   order.Id,
                   order.OrderNumber,
                   order.CustomerId,
                   customer.Name,
                   order.Status.ToString(),
                   order.Items.Count))
            .ToListAsync(cancellationToken);

    public async Task<OrderDetails?> GetAsync(Guid orderId, CancellationToken cancellationToken = default)
    {
        var order = await dbContext.Orders.AsNoTracking()
            .Include(item => item.Items)
            .SingleOrDefaultAsync(item => item.Id == orderId, cancellationToken);
        if (order is null)
        {
            return null;
        }

        var customerName = await dbContext.Customers.AsNoTracking()
            .Where(item => item.Id == order.CustomerId)
            .Select(item => item.Name)
            .SingleOrDefaultAsync(cancellationToken) ?? "Unknown customer";

        return new OrderDetails(
            order.Id,
            order.OrderNumber,
            order.CustomerId,
            customerName,
            order.Status.ToString(),
            order.Items.Select(item => new OrderItemDetails(item.Id, item.ProductId, item.Quantity)).ToArray());
    }
}
