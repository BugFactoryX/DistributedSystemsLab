namespace DistributedSystemsLab.Inventory.Availability;

internal sealed class InventoryAvailabilityService(IDbContextFactory<InventoryDbContext> contextFactory)
    : InventoryAvailability.InventoryAvailabilityBase
{
    internal const string AccessPolicy = "orders-service-identity";

    public override async Task<AvailabilityResponse> GetAvailability(AvailabilityRequest request, ServerCallContext context)
    {
        if (string.IsNullOrEmpty(request.Sku) || request.Sku.Length > StockItem.MaximumSkuLength ||
            request.Sku.Any(value => !char.IsAsciiLetterOrDigit(value) && value is not ('-' or '_' or '.')))
        {
            throw new RpcException(new Grpc.Core.Status(Grpc.Core.StatusCode.InvalidArgument, "The SKU is invalid."));
        }

        await using var database = await contextFactory.CreateDbContextAsync(context.CancellationToken);
        var available = await database.Stock.AsNoTracking().Where(item => item.Sku == request.Sku)
            .Select(item => (int?)(item.OnHand - item.Reserved - item.Allocated))
            .SingleOrDefaultAsync(context.CancellationToken)
            ?? throw new RpcException(new Grpc.Core.Status(Grpc.Core.StatusCode.NotFound, "The SKU is unknown."));
        return new AvailabilityResponse { Sku = request.Sku, AvailableQuantity = available };
    }
}
