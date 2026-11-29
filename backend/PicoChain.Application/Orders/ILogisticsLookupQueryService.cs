namespace PicoChain.Application.Orders;

public sealed record CustomerLookupItem(Guid Id, string CustomerNumber, string Name);
public sealed record ProductLookupItem(Guid Id, string Sku, string Name);
public sealed record CarrierLookupItem(Guid Id, string CarrierCode, string Name);

public interface ILogisticsLookupQueryService
{
    Task<IReadOnlyList<CustomerLookupItem>> ListCustomersAsync(CancellationToken cancellationToken = default);
    Task<IReadOnlyList<ProductLookupItem>> ListProductsAsync(CancellationToken cancellationToken = default);
    Task<IReadOnlyList<CarrierLookupItem>> ListCarriersAsync(CancellationToken cancellationToken = default);
}
