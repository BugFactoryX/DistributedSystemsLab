namespace DistributedSystemsLab.IntegrationTests.Core;

[Collection("PostgreSQL fixtures")]
public sealed class LegacySagaMigrationTests
{
    private const string MessagingMigration = "20261215154901_DurableMessaging";

    [Fact]
    public async Task PendingOrdersRetainExistingPaymentIdsAndMismatchedTermsRequireClosureAsync()
    {
        var cancellation = TestContext.Current.CancellationToken;
        await using var fixture = new CorePostgresFixture();
        await fixture.InitializeAsync(MessagingMigration);
        await using var database = fixture.Orders(migrate: true).CreateDbContext();
        var matching = await SeedAsync(database, paymentAmount: 250, cancellation);
        var mismatched = await SeedAsync(database, paymentAmount: 400, cancellation);
        var stockOnly = await SeedAsync(database, paymentAmount: null, cancellation);

        await database.Database.MigrateAsync(cancellation);

        Assert.Equal($"Reserving|{matching.PaymentOperation:D}|{matching.ReserveCommand:D}",
            await ReadSagaAsync(database, matching.Order, cancellation));
        Assert.Equal($"LegacyClosure|{mismatched.PaymentOperation:D}|{mismatched.ReserveCommand:D}",
            await ReadSagaAsync(database, mismatched.Order, cancellation));
        Assert.Equal($"Reserving||{stockOnly.ReserveCommand:D}",
            await ReadSagaAsync(database, stockOnly.Order, cancellation));
        Assert.Equal(5, await database.Outbox.CountAsync(cancellation));
    }

    private static async Task<LegacyOrder> SeedAsync(OrdersDbContext database, long? paymentAmount, CancellationToken cancellationToken)
    {
        var order = Guid.NewGuid();
        var reserveCommand = Guid.NewGuid();
        var initial = JsonSerializer.Serialize(new { OrderId = order, OperationId = order, Items = new[] { new { Sku = "LAB-PEN", Quantity = 1 } } });
        await database.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO public.orders ("Id", "AcceptedAt", "State", "Currency", "TotalMinor")
                VALUES ({order}, now(), 'Pending', 'USD', 250);
            INSERT INTO public.order_lines ("OrderId", "Sku", "Quantity", "UnitPriceMinor")
                VALUES ({order}, 'LAB-PEN', 1, 250);
            INSERT INTO public.outbox ("Id", "OrderId", "MessageType", "SchemaVersion", "OccurredAt", "Payload", "PublishedAt")
                VALUES ({reserveCommand}, {order}, 'ReserveStock', 1, now(), CAST({initial} AS jsonb), now());
            """, cancellationToken);

        if (paymentAmount is null)
        {
            return new LegacyOrder(order, reserveCommand, null);
        }

        var paymentOperation = Guid.NewGuid();
        var payment = JsonSerializer.Serialize(new { orderId = order, operationId = paymentOperation, amountMinor = paymentAmount, currency = "USD" });
        await database.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO public.outbox ("Id", "OrderId", "MessageType", "SchemaVersion", "OccurredAt", "Payload", "PublishedAt")
            VALUES ({Guid.NewGuid()}, {order}, 'AuthorizePayment', 1, now(), CAST({payment} AS jsonb), now());
            """, cancellationToken);
        return new LegacyOrder(order, reserveCommand, paymentOperation);
    }

    private static Task<string> ReadSagaAsync(OrdersDbContext database, Guid orderId, CancellationToken cancellationToken) =>
        database.Database.SqlQuery<string>($"""
            SELECT concat("Phase", '|', "PaymentOperationId", '|', "ForwardCommandId") AS "Value"
            FROM public.order_sagas WHERE "OrderId" = {orderId}
            """).SingleAsync(cancellationToken);

    private sealed record LegacyOrder(Guid Order, Guid ReserveCommand, Guid? PaymentOperation);
}
