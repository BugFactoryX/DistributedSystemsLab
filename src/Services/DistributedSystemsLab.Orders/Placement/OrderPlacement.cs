namespace DistributedSystemsLab.Orders.Placement;

public sealed partial class OrderPlacement(
    IDbContextFactory<OrdersDbContext> contextFactory, TimeProvider clock, ILogger<OrderPlacement> logger)
{
    public async Task<OrderAcceptance> AcceptAsync(OrderRequest request, CancellationToken cancellationToken)
    {
        using var activity = ServiceTelemetry.Source.StartActivity("orders.accept");
        var result = await SaveOrReplayAsync(request, cancellationToken);
        ServiceTelemetry.Record(activity, result.Outcome.ToString());
        if (result.Receipt is { } receipt)
        {
            activity?.SetTag("lab.order.id", receipt.OrderId.ToString("D"));
            LogReceipt(logger, receipt.OrderId);
        }

        return result;
    }

    private async Task<OrderAcceptance> SaveOrReplayAsync(OrderRequest request, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!OrderFingerprint.TryNormalize(request, out var items))
        {
            return new OrderAcceptance(OrderOutcome.InvalidRequest);
        }

        var fingerprint = OrderFingerprint.Compute(items);
        await using var database = await contextFactory.CreateDbContextAsync(cancellationToken);
        await using var transaction = await database.Database.BeginTransactionAsync(
            IsolationLevel.ReadCommitted, cancellationToken);
        var scope = JsonSerializer.Serialize(new[] { request.CallerId, OrderOperation.PlaceOrder.ToString(), request.IdempotencyKey });
        // Lock the whole scope before checking offers so every contender observes the earlier committed result.
        await database.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT pg_advisory_xact_lock(hashtextextended({scope}, 0))", cancellationToken);
        var existing = await FindAcceptanceAsync(database, request, fingerprint, cancellationToken);
        if (existing is not null)
        {
            return existing;
        }

        var skus = items.Select(item => item.Sku).ToArray();
        var offers = await database.Offers.AsNoTracking().Where(offer => skus.Contains(offer.Sku))
            .ToListAsync(cancellationToken);
        if (offers.Count != items.Count)
        {
            return new OrderAcceptance(OrderOutcome.OfferUnavailable);
        }

        var currency = offers[0].Currency;
        if (currency.Length != OrderOffer.CurrencyLength || !currency.All(char.IsAsciiLetterUpper))
        {
            return new OrderAcceptance(OrderOutcome.InvalidOfferCurrency);
        }

        if (offers.Any(offer => !StringComparer.Ordinal.Equals(offer.Currency, currency)))
        {
            return new OrderAcceptance(OrderOutcome.MixedCurrencies);
        }

        var orderId = Guid.NewGuid();
        var acceptedAt = DateTimeOffset.FromUnixTimeMilliseconds(clock.GetUtcNow().ToUnixTimeMilliseconds());
        var lines = items.Select(item => new OrderLine(orderId, item, offers.Single(offer => offer.Sku == item.Sku)))
            .ToList();
        var order = new Order(orderId, acceptedAt, currency, lines);
        if (order.TotalMinor <= 0)
        {
            return new OrderAcceptance(OrderOutcome.NonPayableTotal);
        }

        database.Orders.Add(order);
        database.Idempotency.Add(new OrderIdempotency(request, fingerprint, order.Id));
        var reservation = new OutboxMessage(order, items);
        database.Outbox.Add(reservation);
        database.Sagas.Add(new OrderSaga(order.Id, reservation.Id, acceptedAt));
        await database.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return new OrderAcceptance(OrderOutcome.Accepted,
            new OrderReceipt(order.Id, order.AcceptedAt, order.TotalMinor, order.Currency));
    }

    private static async Task<OrderAcceptance?> FindAcceptanceAsync(
        OrdersDbContext database, OrderRequest request, string fingerprint, CancellationToken cancellationToken)
    {
        var existing = await (
            from key in database.Idempotency.AsNoTracking()
            join order in database.Orders.AsNoTracking() on key.OrderId equals order.Id
            where key.CallerId == request.CallerId && key.Operation == OrderOperation.PlaceOrder &&
                key.Key == request.IdempotencyKey
            select new StoredAcceptance(key.Fingerprint,
                new OrderReceipt(order.Id, order.AcceptedAt, order.TotalMinor, order.Currency)))
            .SingleOrDefaultAsync(cancellationToken);

        if (existing is null)
        {
            return null;
        }

        return StringComparer.Ordinal.Equals(existing.Fingerprint, fingerprint)
            ? new OrderAcceptance(OrderOutcome.Accepted, existing.Receipt)
            : new OrderAcceptance(OrderOutcome.Conflict);
    }

    private sealed record StoredAcceptance(string Fingerprint, OrderReceipt Receipt);

    [LoggerMessage(Level = LogLevel.Information, Message = "Order acceptance returned receipt {OrderId}")]
    private static partial void LogReceipt(ILogger logger, Guid orderId);
}
