namespace DistributedSystemsLab.Orders.Http;

internal sealed class OrdersQueries(IDbContextFactory<OrdersDbContext> contextFactory)
{
    public async Task<OrderView?> FindAsync(Guid orderId, string? caller, CancellationToken cancellationToken)
    {
        if (caller is null)
        {
            return null;
        }

        await using var database = await contextFactory.CreateDbContextAsync(cancellationToken);
        var order = await Owned(database, orderId, caller).Include(record => record.Lines)
            .SingleOrDefaultAsync(cancellationToken);
        return order is null ? null : new OrderView(order.Id, order.State.ToString(), order.AcceptedAt, order.TotalMinor,
            order.Currency, [.. order.Lines.OrderBy(line => line.Sku, StringComparer.Ordinal).Select(line => new OrderItemView(line.Sku, line.Quantity, line.UnitPriceMinor))]);
    }

    public async Task<OrderEventView[]?> FindEventsAsync(Guid orderId, string? caller, CancellationToken cancellationToken)
    {
        if (caller is null)
        {
            return null;
        }

        await using var database = await contextFactory.CreateDbContextAsync(cancellationToken);
        var acceptedAt = await Owned(database, orderId, caller).Select(order => (DateTimeOffset?)order.AcceptedAt)
            .SingleOrDefaultAsync(cancellationToken);
        if (acceptedAt is null)
        {
            return null;
        }

        var history = await database.SagaEvents.AsNoTracking().Where(entry => entry.OrderId == orderId)
            .OrderBy(entry => entry.Version).ToArrayAsync(cancellationToken);
        return [new("OrderAccepted", acceptedAt.Value), .. history.Select(entry => new OrderEventView(entry.Kind.ToString(), entry.OccurredAt))];
    }

    public async Task<OfferView[]> OffersAsync(CancellationToken cancellationToken)
    {
        await using var database = await contextFactory.CreateDbContextAsync(cancellationToken);
        return await database.Offers.AsNoTracking().OrderBy(offer => offer.Sku)
            .Select(offer => new OfferView(offer.Sku, offer.UnitPriceMinor, offer.Currency)).ToArrayAsync(cancellationToken);
    }

    public async Task<bool> HasOfferAsync(string sku, CancellationToken cancellationToken)
    {
        await using var database = await contextFactory.CreateDbContextAsync(cancellationToken);
        return await database.Offers.AnyAsync(offer => offer.Sku == sku, cancellationToken);
    }

    private static IQueryable<Order> Owned(OrdersDbContext database, Guid orderId, string caller)
    {
        return database.Orders.AsNoTracking().Where(order => order.Id == orderId &&
            database.Idempotency.Any(entry => entry.OrderId == order.Id && entry.CallerId == caller &&
                entry.Operation == OrderOperation.PlaceOrder));
    }
}

internal sealed record OrderView(Guid OrderId, string State, DateTimeOffset AcceptedAt, long TotalMinor, string Currency,
    OrderItemView[] Items);

internal sealed record OrderItemView(string Sku, int Quantity, long UnitPriceMinor);

internal sealed record OrderEventView(string Type, DateTimeOffset OccurredAt);

internal sealed record OfferView(string Sku, long UnitPriceMinor, string Currency);
