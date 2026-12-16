namespace DistributedSystemsLab.IntegrationTests.Saga;

internal static class SagaLab
{
    public static async Task<Guid> PlaceAsync(LabApi api, string sku, string token, CancellationToken cancellationToken)
    {
        using var response = await api.PlaceAsync(Guid.NewGuid().ToString("N"), sku, 1, token, cancellationToken);
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        using var receipt = await LabApi.ReadAsync(response, cancellationToken);
        return receipt.RootElement.GetProperty("orderId").GetGuid();
    }

    public static async Task AssertCancellationAcceptedAsync(LabApi api, Guid orderId, string token, CancellationToken cancellationToken)
    {
        using var response = await api.CancelAsync(orderId, token, cancellationToken);
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        Assert.Equal($"/api/v1/orders/{orderId:D}", response.Headers.Location?.OriginalString);
    }

    public static Task<string> OwnerTokenAsync(LabApi api, CancellationToken cancellationToken) =>
        api.TokenAsync("lab-orders", "orders_automation", cancellationToken);

    public static async Task AssertHttpStateAsync(LabApi api, Guid orderId, string state, string token, CancellationToken cancellationToken)
    {
        await MessagingLab.UntilAsync("The order was unavailable through the Gateway after recovery.", async deadline =>
        {
            using var response = await api.GetAsync($"/api/v1/orders/{orderId:D}", token, deadline);
            if (response.StatusCode is HttpStatusCode.ServiceUnavailable or HttpStatusCode.BadGateway)
            {
                return false;
            }

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            using var document = await LabApi.ReadAsync(response, deadline);
            Assert.Equal(state, document.RootElement.GetProperty("state").GetString());
            return true;
        }, cancellationToken);
    }

    public static async Task<string[]> HistoryAsync(LabApi api, Guid orderId, string token, CancellationToken cancellationToken)
    {
        using var response = await api.GetAsync($"/api/v1/orders/{orderId:D}/events", token, cancellationToken);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var document = await LabApi.ReadAsync(response, cancellationToken);
        return [.. document.RootElement.EnumerateArray().Select(entry => entry.GetProperty("type").GetString() ?? string.Empty)];
    }

    public static Task AwaitStateAsync(MessagingLab lab, Guid orderId, string state, CancellationToken cancellationToken) =>
        AwaitSqlAsync(lab, MessagingLab.Orders, $"""SELECT "State" FROM public.orders WHERE "Id" = '{orderId:D}'""",
            state, $"Order {orderId:D} did not reach {state}.", cancellationToken);

    public static Task AwaitPublishedAsync(MessagingLab lab, Guid orderId, string type, CancellationToken cancellationToken) =>
        AwaitSqlAsync(lab, MessagingLab.Orders, $"""
            SELECT EXISTS (SELECT 1 FROM public.outbox
                WHERE "OrderId" = '{orderId:D}' AND "MessageType" = '{type}' AND "PublishedAt" IS NOT NULL)
            """, "t", $"{type} was not confirmed for {orderId:D}.", cancellationToken);

    public static Task AwaitResultAsync(MessagingLab lab, Guid cause, string type, string outcome, CancellationToken cancellationToken) =>
        AwaitSqlAsync(lab, MessagingLab.Orders, $"""
            SELECT count(*) FROM public.inbox WHERE "MessageType" = '{type}'
                AND "Envelope"->>'causationid' = '{cause:D}' AND "Envelope"->'data'->>'outcome' = '{outcome}'
            """, "1", $"{type} was not observed for command {cause:D}.", cancellationToken);

    public static Task AwaitSqlAsync(MessagingLab lab, string database, string sql, string expected,
        string explanation, CancellationToken cancellationToken) =>
        MessagingLab.UntilAsync(explanation, async token =>
            await ScalarAsync(lab, database, sql, token) == expected, cancellationToken);

    public static async Task<string> ScalarAsync(MessagingLab lab, string database, string sql, CancellationToken cancellationToken) =>
        (await lab.SqlAsync(database, sql, cancellationToken)).Trim();

    public static async Task<Guid> OutboxIdAsync(
        MessagingLab lab, string database, Guid orderId, string type, CancellationToken cancellationToken) =>
        Guid.Parse(await ScalarAsync(lab, database, $"""
            SELECT "Id" FROM public.outbox WHERE "OrderId" = '{orderId:D}' AND "MessageType" = '{type}'
            ORDER BY "OccurredAt", "Id" LIMIT 1
            """, cancellationToken));

    public static Task<string> StockAsync(MessagingLab lab, string sku, CancellationToken cancellationToken) =>
        ScalarAsync(lab, MessagingLab.Inventory, $"""
            SELECT "Reserved", "Allocated" FROM public.stock WHERE "Sku" = '{sku}'
            """, cancellationToken);

    public static Task<string> ReservationAsync(MessagingLab lab, Guid orderId, CancellationToken cancellationToken) =>
        ScalarAsync(lab, MessagingLab.Inventory, $"""
            SELECT "State" FROM public.reservations WHERE "OperationId" = '{orderId:D}' AND "OrderId" = '{orderId:D}'
            """, cancellationToken);

    public static Task<string> PaymentAsync(MessagingLab lab, Guid orderId, CancellationToken cancellationToken) =>
        ScalarAsync(lab, MessagingLab.Payments, $"""
            SELECT "State", "AmountMinor", "ReversedAt" IS NOT NULL FROM public.payment_operations WHERE "OrderId" = '{orderId:D}'
            """, cancellationToken);

    public static Task<string> AllowPublishAsync(
        MessagingLab lab, string database, Guid messageId, CancellationToken cancellationToken) =>
        lab.SqlAsync(database, $"""
            UPDATE public.outbox SET "NextAttemptAt" = NULL WHERE "Id" = '{messageId:D}'
            """, cancellationToken);

    public static Task<string> ReplayAsync(MessagingLab lab, string database, Guid messageId, CancellationToken cancellationToken) =>
        lab.SqlAsync(database, $"""
            UPDATE public.outbox SET "PublishedAt" = NULL, "NextAttemptAt" = NULL WHERE "Id" = '{messageId:D}'
            """, cancellationToken);
}
