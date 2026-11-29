using Microsoft.EntityFrameworkCore;
using PicoChain.Application.Orders;
using PicoChain.Infrastructure.Persistence;

namespace PicoChain.Infrastructure.Orders;

public sealed class LogisticsLookupQueryService(PicoChainDbContext dbContext) : ILogisticsLookupQueryService
{
    public async Task<IReadOnlyList<CustomerLookupItem>> ListCustomersAsync(CancellationToken cancellationToken = default) =>
        await dbContext.Customers.AsNoTracking()
            .OrderBy(item => item.CustomerNumber)
            .Select(item => new CustomerLookupItem(item.Id, item.CustomerNumber, item.Name))
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<ProductLookupItem>> ListProductsAsync(CancellationToken cancellationToken = default) =>
        await dbContext.Products.AsNoTracking()
            .OrderBy(item => item.Sku)
            .Select(item => new ProductLookupItem(item.Id, item.Sku, item.Name))
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<CarrierLookupItem>> ListCarriersAsync(CancellationToken cancellationToken = default) =>
        await dbContext.Carriers.AsNoTracking()
            .OrderBy(item => item.CarrierCode)
            .Select(item => new CarrierLookupItem(item.Id, item.CarrierCode, item.Name))
            .ToListAsync(cancellationToken);
}
