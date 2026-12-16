namespace DistributedSystemsLab.IntegrationTests.Saga;

[Collection("live lab services")]
public sealed class OrderSagaTests
{
    [Fact]
    public async Task SuccessfulOrderConfirmsOnlyAfterPaymentAndStockAllocationAsync()
    {
        var cancellation = TestContext.Current.CancellationToken;
        var lab = await MessagingLab.OpenAsync(cancellation);
        using var api = new LabApi(lab.Environment);
        var owner = await SagaLab.OwnerTokenAsync(api, cancellation);
        var sku = await lab.SeedOfferAsync(cancellation);

        var order = await SagaLab.PlaceAsync(api, sku, owner, cancellation);
        await SagaLab.AwaitStateAsync(lab, order, "Confirmed", cancellation);

        await SagaLab.AssertHttpStateAsync(api, order, "Confirmed", owner, cancellation);
        Assert.Equal("Allocated", await SagaLab.ReservationAsync(lab, order, cancellation));
        Assert.Equal("0|1", await SagaLab.StockAsync(lab, sku, cancellation));
        Assert.Equal("Authorized|250|f", await SagaLab.PaymentAsync(lab, order, cancellation));
        string[] expected = ["OrderAccepted", "StockReserved", "PaymentAuthorized", "StockCommitted", "OrderConfirmed"];
        Assert.Equal(expected, await SagaLab.HistoryAsync(api, order, owner, cancellation));
        using var tooLate = await api.CancelAsync(order, owner, cancellation);
        Assert.Equal(HttpStatusCode.Conflict, tooLate.StatusCode);

        var other = await api.TokenAsync("lab-orders-other", "other_automation", cancellation);
        var reader = await api.TokenAsync("lab-orders-read", "read_automation", cancellation);
        using var foreign = await api.CancelAsync(order, other, cancellation);
        using var readOnly = await api.CancelAsync(order, reader, cancellation);
        Assert.Equal(HttpStatusCode.NotFound, foreign.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, readOnly.StatusCode);
    }

    [Theory]
    [InlineData(0, 250, "StockRejected")]
    [InlineData(20, 5_001, "PaymentDeclined")]
    public async Task InventoryShortageAndPaymentDeclineCloseEveryIssuedOperationAsync(int quantity, int price, string refusal)
    {
        var cancellation = TestContext.Current.CancellationToken;
        var lab = await MessagingLab.OpenAsync(cancellation);
        using var api = new LabApi(lab.Environment);
        var owner = await SagaLab.OwnerTokenAsync(api, cancellation);
        var sku = await lab.SeedOfferAsync(cancellation, quantity, price);

        var order = await SagaLab.PlaceAsync(api, sku, owner, cancellation);
        await SagaLab.AwaitStateAsync(lab, order, "Cancelled", cancellation);

        await SagaLab.AssertHttpStateAsync(api, order, "Cancelled", owner, cancellation);
        Assert.Equal("Released", await SagaLab.ReservationAsync(lab, order, cancellation));
        Assert.Equal("0|0", await SagaLab.StockAsync(lab, sku, cancellation));
        var history = await SagaLab.HistoryAsync(api, order, owner, cancellation);
        Assert.Contains(refusal, history);
        Assert.Contains("StockClosed", history);
        Assert.Equal("OrderCancelled", history[^1]);
        var payment = await SagaLab.PaymentAsync(lab, order, cancellation);
        if (quantity == 0)
        {
            Assert.Empty(payment);
            Assert.DoesNotContain("PaymentClosed", history);
        }
        else
        {
            Assert.Equal($"Reversed|{price}|t", payment);
            Assert.Contains("PaymentClosed", history);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task LateReserveAndCommitAfterAnExplicitCancellationOrExpiredResultHaveNoStockEffectAsync(bool expire)
    {
        var cancellation = TestContext.Current.CancellationToken;
        var lab = await MessagingLab.OpenAsync(cancellation);
        using var api = new LabApi(lab.Environment);
        var owner = await SagaLab.OwnerTokenAsync(api, cancellation);
        var sku = await lab.SeedOfferAsync(cancellation);
        Guid order;
        Guid original = Guid.Empty;
        try
        {
            await lab.ServiceAsync("stop", MessagingLab.Broker, cancellation);
            order = await SagaLab.PlaceAsync(api, sku, owner, cancellation);
            original = await SagaLab.OutboxIdAsync(lab, MessagingLab.Orders, order, MessageRoutes.ReserveStock, cancellation);
            await lab.SqlAsync(MessagingLab.Orders, $"""
                UPDATE public.outbox SET "NextAttemptAt" = clock_timestamp() + interval '10 minutes',
                    "LeaseId" = NULL, "LeaseUntil" = NULL
                WHERE "Id" = '{original:D}' AND "PublishedAt" IS NULL
                """, cancellation);
            Assert.Empty(await SagaLab.ReservationAsync(lab, order, cancellation));
            await SagaLab.AssertHttpStateAsync(api, order, "Pending", owner, cancellation);

            if (expire)
            {
                await ExpireForwardBudgetAsync(lab, order, cancellation);
            }
            else
            {
                await SagaLab.AssertCancellationAcceptedAsync(api, order, owner, cancellation);
            }

            await SagaLab.AssertHttpStateAsync(api, order, "Cancelling", owner, cancellation);
            await lab.RestoreAsync(MessagingLab.Broker);
            await SagaLab.AwaitStateAsync(lab, order, "Cancelled", cancellation);

            Assert.Equal("Released", await SagaLab.ReservationAsync(lab, order, cancellation));
            Assert.Equal("0", await SagaLab.ScalarAsync(lab, MessagingLab.Inventory, $"""
                SELECT count(*) FROM public.reservation_lines WHERE "OperationId" = '{order:D}'
                """, cancellation));
            await lab.ServiceAsync("stop", MessagingLab.Inventory, cancellation);
            await lab.RestoreAsync(MessagingLab.Inventory);
            await SagaLab.AllowPublishAsync(lab, MessagingLab.Orders, original, cancellation);
            await SagaLab.AwaitResultAsync(lab, original, MessageRoutes.StockRejected, "closed", cancellation);

            var lateCommit = Guid.NewGuid();
            await lab.SqlAsync(MessagingLab.Orders, $$"""
                INSERT INTO public.outbox ("Id", "OrderId", "MessageType", "SchemaVersion", "OccurredAt", "Payload")
                VALUES ('{{lateCommit:D}}', '{{order:D}}', 'CommitStock', 1, now(),
                    '{"orderId":"{{order:D}}","operationId":"{{order:D}}"}')
                """, cancellation);
            await SagaLab.AwaitResultAsync(lab, lateCommit, MessageRoutes.StockCommitRejected, "closed", cancellation);
            Assert.Equal("0|0", await SagaLab.StockAsync(lab, sku, cancellation));
            await SagaLab.AssertHttpStateAsync(api, order, "Cancelled", owner, cancellation);
            Assert.Contains(expire ? "ForwardResultUnverified" : "CancellationRequested",
                await SagaLab.HistoryAsync(api, order, owner, cancellation));
        }
        finally
        {
            try
            {
                await Task.WhenAll(lab.RestoreAsync(MessagingLab.Broker), lab.RestoreAsync(MessagingLab.Inventory));
            }
            finally
            {
                if (original != Guid.Empty)
                {
                    using var cleanup = new CancellationTokenSource(TimeSpan.FromSeconds(45));
                    await SagaLab.AllowPublishAsync(lab, MessagingLab.Orders, original, cleanup.Token);
                }
            }
        }
    }

    [Fact]
    public async Task LateAuthorizeAfterCancellationAndPaymentsRestartUsesTheUnseenOperationTombstoneAsync()
    {
        var cancellation = TestContext.Current.CancellationToken;
        var lab = await MessagingLab.OpenAsync(cancellation);
        using var api = new LabApi(lab.Environment);
        var owner = await SagaLab.OwnerTokenAsync(api, cancellation);
        var sku = await lab.SeedOfferAsync(cancellation);
        try
        {
            await lab.ServiceAsync("stop", MessagingLab.Inventory, cancellation);
            var order = await SagaLab.PlaceAsync(api, sku, owner, cancellation);
            await using var held = new DeferredOutbox(lab, MessagingLab.Orders, order, MessageRoutes.AuthorizePayment);
            await held.InstallAsync(cancellation);
            await lab.RestoreAsync(MessagingLab.Inventory);
            await SagaLab.AwaitSqlAsync(lab, MessagingLab.Orders, $"""
                SELECT count(*) FROM public.outbox WHERE "OrderId" = '{order:D}' AND "MessageType" = 'AuthorizePayment'
                    AND "PublishedAt" IS NULL AND "NextAttemptAt" > clock_timestamp()
                """, "1", "The first authorization was not durably withheld.", cancellation);
            var authorization = await SagaLab.OutboxIdAsync(lab, MessagingLab.Orders, order, MessageRoutes.AuthorizePayment, cancellation);
            Assert.Empty(await SagaLab.PaymentAsync(lab, order, cancellation));

            await SagaLab.AssertCancellationAcceptedAsync(api, order, owner, cancellation);
            await SagaLab.AwaitStateAsync(lab, order, "Cancelled", cancellation);
            Assert.Equal("Reversed||t", await SagaLab.PaymentAsync(lab, order, cancellation));
            await lab.ServiceAsync("stop", MessagingLab.Payments, cancellation);
            await lab.RestoreAsync(MessagingLab.Payments);
            await SagaLab.AllowPublishAsync(lab, MessagingLab.Orders, authorization, cancellation);
            await SagaLab.AwaitResultAsync(lab, authorization, MessageRoutes.PaymentDeclined, "closed", cancellation);

            Assert.Equal("Reversed||t", await SagaLab.PaymentAsync(lab, order, cancellation));
            Assert.Equal("0|0", await SagaLab.StockAsync(lab, sku, cancellation));
            await SagaLab.AssertHttpStateAsync(api, order, "Cancelled", owner, cancellation);
        }
        finally
        {
            await Task.WhenAll(lab.RestoreAsync(MessagingLab.Inventory), lab.RestoreAsync(MessagingLab.Payments));
        }
    }

    [Fact]
    public async Task ConcurrentCancellationCompensatesAnAppliedAuthorizationAndRepeatsHaveOneEffectAsync()
    {
        var cancellation = TestContext.Current.CancellationToken;
        var lab = await MessagingLab.OpenAsync(cancellation);
        using var api = new LabApi(lab.Environment);
        var owner = await SagaLab.OwnerTokenAsync(api, cancellation);
        var sku = await lab.SeedOfferAsync(cancellation);
        var fixture = MessagingLab.NewFixtureName();
        Guid order;
        try
        {
            await lab.ServiceAsync("stop", MessagingLab.Payments, cancellation);
            order = await SagaLab.PlaceAsync(api, sku, owner, cancellation);
            await SagaLab.AwaitPublishedAsync(lab, order, MessageRoutes.AuthorizePayment, cancellation);
            await lab.ServiceAsync("stop", MessagingLab.Inventory, cancellation);
            await lab.StartFaultAsync(fixture, MessagingLab.Payments, "ConsumerExitAfterCommit", order, cancellation);
            await MessagingLab.UntilAsync("Payments did not terminate after committing the original authorization.", async token =>
                (await lab.FaultExitAsync(fixture, token)).Trim() == "exited|72", cancellation);
            Assert.Equal("Authorized|250|f", await SagaLab.PaymentAsync(lab, order, cancellation));

            await Task.WhenAll(Enumerable.Range(0, 6)
                .Select(_ => SagaLab.AssertCancellationAcceptedAsync(api, order, owner, cancellation)));
            await SagaLab.AssertHttpStateAsync(api, order, "Cancelling", owner, cancellation);
        }
        finally
        {
            try
            {
                await lab.RestoreAsync(MessagingLab.Payments, fixture);
            }
            finally
            {
                await lab.RestoreAsync(MessagingLab.Inventory);
            }
        }

        await SagaLab.AwaitStateAsync(lab, order, "Cancelled", cancellation);
        Assert.Equal("Reversed|250|t", await SagaLab.PaymentAsync(lab, order, cancellation));
        Assert.Equal("0|0", await SagaLab.StockAsync(lab, sku, cancellation));
        var closePayment = await SagaLab.OutboxIdAsync(lab, MessagingLab.Orders, order, MessageRoutes.ClosePayment, cancellation);
        var reversalTime = await ReversalTimeAsync(lab, order, cancellation);
        var history = await SagaLab.HistoryAsync(api, order, owner, cancellation);
        Assert.Single(history, kind => kind == "CancellationRequested");
        Assert.Single(history, kind => kind == "PaymentClosed");
        Assert.Single(history, kind => kind == "OrderCancelled");

        await SagaLab.ReplayAsync(lab, MessagingLab.Orders, closePayment, cancellation);
        await MessagingLab.UntilAsync("Payments did not receive the duplicate close command.", async token =>
            (await lab.LogsAsync(MessagingLab.Payments, token)).Split('\n').Any(line =>
                line.Contains(closePayment.ToString("D"), StringComparison.Ordinal) &&
                line.Contains("returned Duplicate", StringComparison.Ordinal)), cancellation);
        var repeatedClosure = Guid.NewGuid();
        await lab.SqlAsync(MessagingLab.Orders, $"""
            INSERT INTO public.outbox ("Id", "OrderId", "MessageType", "SchemaVersion", "OccurredAt", "Payload", "CausationId")
            SELECT '{repeatedClosure:D}', "OrderId", "MessageType", "SchemaVersion", now(), "Payload", "Id"
            FROM public.outbox WHERE "Id" = '{closePayment:D}'
            """, cancellation);
        await SagaLab.AwaitResultAsync(lab, repeatedClosure, MessageRoutes.PaymentClosed, "closed", cancellation);

        Assert.False(string.IsNullOrEmpty(reversalTime));
        Assert.Equal(reversalTime, await ReversalTimeAsync(lab, order, cancellation));
        Assert.Equal(history, await SagaLab.HistoryAsync(api, order, owner, cancellation));
    }

    [Fact]
    public async Task FailedCompensationRemainsVisibleUntilTheOwnerCanVerifyTheReleaseAsync()
    {
        var cancellation = TestContext.Current.CancellationToken;
        var lab = await MessagingLab.OpenAsync(cancellation);
        using var api = new LabApi(lab.Environment);
        var owner = await SagaLab.OwnerTokenAsync(api, cancellation);
        var sku = await lab.SeedOfferAsync(cancellation, unitPriceMinor: 5_001);
        Guid order;
        try
        {
            await lab.ServiceAsync("stop", MessagingLab.Payments, cancellation);
            order = await SagaLab.PlaceAsync(api, sku, owner, cancellation);
            await SagaLab.AwaitPublishedAsync(lab, order, MessageRoutes.AuthorizePayment, cancellation);
            Assert.Equal("1|0", await SagaLab.StockAsync(lab, sku, cancellation));
            await lab.SqlAsync(MessagingLab.Inventory, "REVOKE UPDATE ON TABLE public.stock FROM inventory_runtime", cancellation);
            try
            {
                await lab.RestoreAsync(MessagingLab.Payments);
                await SagaLab.AwaitPublishedAsync(lab, order, MessageRoutes.CloseStock, cancellation);
                var close = await SagaLab.OutboxIdAsync(lab, MessagingLab.Orders, order, MessageRoutes.CloseStock, cancellation);
                await SagaLab.AwaitSqlAsync(lab, MessagingLab.Inventory,
                    $"""SELECT count(*) FROM public.inbox_retries WHERE "Id" = '{close:D}'""",
                    "1", "The failed release did not schedule an owner retry.", cancellation);
                await SagaLab.AwaitStateAsync(lab, order, "NeedsAttention", cancellation);

                await SagaLab.AssertHttpStateAsync(api, order, "NeedsAttention", owner, cancellation);
                Assert.Equal("1|0", await SagaLab.StockAsync(lab, sku, cancellation));
                Assert.Equal("Reserved", await SagaLab.ReservationAsync(lab, order, cancellation));
                Assert.Equal("0", await SagaLab.ScalarAsync(lab, MessagingLab.Inventory, $"""
                    SELECT count(*) FROM public.inbox WHERE "OrderId" = '{order:D}' AND "MessageType" = 'CloseStock'
                    """, cancellation));
                Assert.Equal("Reversed|5001|t", await SagaLab.PaymentAsync(lab, order, cancellation));
            }
            finally
            {
                using var cleanup = new CancellationTokenSource(TimeSpan.FromSeconds(45));
                await lab.SqlAsync(MessagingLab.Inventory, "GRANT UPDATE ON TABLE public.stock TO inventory_runtime", cleanup.Token);
            }
        }
        finally
        {
            await lab.RestoreAsync(MessagingLab.Payments);
        }

        await SagaLab.AwaitStateAsync(lab, order, "Cancelled", cancellation);
        Assert.Equal("0|0", await SagaLab.StockAsync(lab, sku, cancellation));
        Assert.Equal("Released", await SagaLab.ReservationAsync(lab, order, cancellation));
        var history = await SagaLab.HistoryAsync(api, order, owner, cancellation);
        Assert.Single(history, kind => kind == "NeedsAttention");
        Assert.Equal("OrderCancelled", history[^1]);
    }

    [Fact]
    public async Task AServiceRestartContinuesFromTheRecordedAuthorizationStepAsync()
    {
        var cancellation = TestContext.Current.CancellationToken;
        var lab = await MessagingLab.OpenAsync(cancellation);
        using var api = new LabApi(lab.Environment);
        var owner = await SagaLab.OwnerTokenAsync(api, cancellation);
        var sku = await lab.SeedOfferAsync(cancellation);
        var firstProcess = await lab.StartedAtAsync(MessagingLab.Orders, cancellation);
        Guid order;
        string version;
        try
        {
            await lab.ServiceAsync("stop", MessagingLab.Payments, cancellation);
            order = await SagaLab.PlaceAsync(api, sku, owner, cancellation);
            await SagaLab.AwaitPublishedAsync(lab, order, MessageRoutes.AuthorizePayment, cancellation);
            await lab.ServiceAsync("stop", MessagingLab.Orders, cancellation);
            version = await SagaLab.ScalarAsync(lab, MessagingLab.Orders, $"""
                SELECT "Version" FROM public.order_sagas WHERE "OrderId" = '{order:D}' AND "Phase" = 'Authorizing'
                """, cancellation);
            Assert.False(string.IsNullOrEmpty(version));

            await lab.RestoreAsync(MessagingLab.Payments);
            await SagaLab.AwaitSqlAsync(lab, MessagingLab.Payments, $"""
                SELECT count(*) FROM public.outbox WHERE "OrderId" = '{order:D}' AND "MessageType" = 'PaymentAuthorized'
                    AND "PublishedAt" IS NOT NULL
                """, "1", "Payments did not publish while Orders was stopped.", cancellation);
            Assert.Equal("Authorized|250|f", await SagaLab.PaymentAsync(lab, order, cancellation));
        }
        finally
        {
            try
            {
                await lab.RestoreAsync(MessagingLab.Payments);
            }
            finally
            {
                await lab.RestoreAsync(MessagingLab.Orders);
            }
        }

        await SagaLab.AwaitStateAsync(lab, order, "Confirmed", cancellation);
        Assert.NotEqual(firstProcess, await lab.StartedAtAsync(MessagingLab.Orders, cancellation));
        Assert.Equal("t", await SagaLab.ScalarAsync(lab, MessagingLab.Orders, $"""
            SELECT "Version" > {version} AND "NextActionAt" IS NULL FROM public.order_sagas WHERE "OrderId" = '{order:D}'
            """, cancellation));
        Assert.Equal("0|1", await SagaLab.StockAsync(lab, sku, cancellation));
        await SagaLab.AssertHttpStateAsync(api, order, "Confirmed", owner, cancellation);
    }

    [Fact]
    public async Task AContendedOrderDoesNotBlockAnotherDueSagaAsync()
    {
        var cancellation = TestContext.Current.CancellationToken;
        var lab = await MessagingLab.OpenAsync(cancellation);
        using var api = new LabApi(lab.Environment);
        var owner = await SagaLab.OwnerTokenAsync(api, cancellation);
        var sku = await lab.SeedOfferAsync(cancellation);
        Guid first;
        Guid second;
        try
        {
            await lab.ServiceAsync("stop", MessagingLab.Inventory, cancellation);
            first = await SagaLab.PlaceAsync(api, sku, owner, cancellation);
            second = await SagaLab.PlaceAsync(api, sku, owner, cancellation);
            var scope = $"saga:{first:N}";
            var held = lab.SqlAsync(MessagingLab.Orders, $"""
                BEGIN;
                SELECT pg_advisory_xact_lock(hashtextextended('{scope}', 0));
                SELECT pg_sleep(20);
                COMMIT;
                """, cancellation);
            try
            {
                await SagaLab.AwaitSqlAsync(lab, MessagingLab.Orders,
                    $"""SELECT NOT pg_try_advisory_xact_lock(hashtextextended('{scope}', 0))""",
                    "t", "The first order lock was never held by the lab transaction.", cancellation);
                await lab.SqlAsync(MessagingLab.Orders, $"""
                    UPDATE public.order_sagas SET "NextActionAt" = clock_timestamp() - interval '2 seconds'
                    WHERE "OrderId" = '{first:D}';
                    UPDATE public.order_sagas SET "NextActionAt" = clock_timestamp() - interval '1 second'
                    WHERE "OrderId" = '{second:D}';
                    """, cancellation);

                await SagaLab.AwaitSqlAsync(lab, MessagingLab.Orders,
                    $"""SELECT "Attempts" FROM public.order_sagas WHERE "OrderId" = '{second:D}'""",
                    "2", "The unrelated due order did not advance.", cancellation);
                Assert.False(held.IsCompleted, "Reconciliation waited for the other order's lock to be released.");
                Assert.Equal("1", await SagaLab.ScalarAsync(lab, MessagingLab.Orders,
                    $"""SELECT "Attempts" FROM public.order_sagas WHERE "OrderId" = '{first:D}'""", cancellation));
            }
            finally
            {
                await held;
            }
        }
        finally
        {
            await lab.RestoreAsync(MessagingLab.Inventory);
        }

        await SagaLab.AwaitStateAsync(lab, first, "Confirmed", cancellation);
        await SagaLab.AwaitStateAsync(lab, second, "Confirmed", cancellation);
        Assert.Equal("0|2", await SagaLab.StockAsync(lab, sku, cancellation));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AWithheldBusinessResponseIsReconciledByStableOperationBeforeTheOriginalArrivesAsync(bool sampled)
    {
        var cancellation = TestContext.Current.CancellationToken;
        var lab = await MessagingLab.OpenAsync(cancellation);
        using var api = new LabApi(lab.Environment);
        var owner = await SagaLab.OwnerTokenAsync(api, cancellation);
        var sku = await lab.SeedOfferAsync(cancellation);
        try
        {
            await lab.ServiceAsync("stop", MessagingLab.Inventory, cancellation);
            using var trace = new Activity("lab.saga.reconciliation.test").SetIdFormat(ActivityIdFormat.W3C);
            trace.ActivityTraceFlags = sampled ? ActivityTraceFlags.Recorded : ActivityTraceFlags.None;
            trace.Start();
            var order = await SagaLab.PlaceAsync(api, sku, owner, cancellation);
            trace.Stop();
            var traceId = trace.TraceId.ToHexString();
            var originalRequest = await SagaLab.OutboxIdAsync(lab, MessagingLab.Orders, order, MessageRoutes.ReserveStock, cancellation);
            var originalTrace = await SagaLab.ScalarAsync(lab, MessagingLab.Orders, $"""
                SELECT "TraceParent" FROM public.outbox WHERE "Id" = '{originalRequest:D}'
                """, cancellation);
            Assert.True(ActivityContext.TryParse(originalTrace, traceState: null, isRemote: true, out var originalContext));
            Assert.Equal(trace.TraceId, originalContext.TraceId);
            Assert.Equal(sampled, originalContext.TraceFlags.HasFlag(ActivityTraceFlags.Recorded));
            await using var missing = new DeferredOutbox(lab, MessagingLab.Inventory, order, MessageRoutes.StockReserved);
            await missing.InstallAsync(cancellation);
            await lab.RestoreAsync(MessagingLab.Inventory);
            await SagaLab.AwaitSqlAsync(lab, MessagingLab.Inventory, $"""
                SELECT count(*) FROM public.outbox WHERE "OrderId" = '{order:D}' AND "MessageType" = 'StockReserved'
                    AND "PublishedAt" IS NULL AND "NextAttemptAt" > clock_timestamp()
                """, "1", "The first business response was not withheld after the owner committed.", cancellation);
            var originalResponse = await SagaLab.OutboxIdAsync(lab, MessagingLab.Inventory, order, MessageRoutes.StockReserved, cancellation);
            Assert.Equal("1|0", await SagaLab.StockAsync(lab, sku, cancellation));

            await SagaLab.AwaitStateAsync(lab, order, "Confirmed", cancellation);

            Assert.Equal("1", await SagaLab.ScalarAsync(lab, MessagingLab.Orders, $"""
                SELECT count(*) FROM public.outbox WHERE "OrderId" = '{order:D}' AND "MessageType" = 'ReserveStock'
                    AND "CausationId" = '{originalRequest:D}' AND "Payload"->>'operationId' = '{order:D}'
                    AND "TraceParent" LIKE '%{traceId}%'
                """, cancellation));
            Assert.Equal("1", await SagaLab.ScalarAsync(lab, MessagingLab.Inventory, $"""
                SELECT count(*) FROM public.inbox WHERE "OrderId" = '{order:D}' AND "MessageType" = 'ReserveStock'
                    AND "Envelope"->>'causationid' = '{originalRequest:D}'
                    AND "Envelope"->>'traceparent' LIKE '%{traceId}%'
                """, cancellation));
            Assert.Equal("0", await SagaLab.ScalarAsync(lab, MessagingLab.Orders, $"""
                SELECT count(*) FROM public.inbox WHERE "Id" = '{originalResponse:D}'
                """, cancellation));
            Assert.Equal("0|1", await SagaLab.StockAsync(lab, sku, cancellation));
            await SagaLab.AllowPublishAsync(lab, MessagingLab.Inventory, originalResponse, cancellation);
            await SagaLab.AwaitResultAsync(lab, originalRequest, MessageRoutes.StockReserved, "reserved", cancellation);
            Assert.Single(await SagaLab.HistoryAsync(api, order, owner, cancellation), kind => kind == "StockReserved");
            await SagaLab.AssertHttpStateAsync(api, order, "Confirmed", owner, cancellation);
        }
        finally
        {
            await lab.RestoreAsync(MessagingLab.Inventory);
        }
    }

    [Fact]
    public async Task FullSagaRecoveryReleasesAllocatedStockAndReversesPaymentAcrossProcessRestartsAsync()
    {
        var cancellation = TestContext.Current.CancellationToken;
        var lab = await MessagingLab.OpenAsync(cancellation);
        using var api = new LabApi(lab.Environment);
        var owner = await SagaLab.OwnerTokenAsync(api, cancellation);
        var sku = await lab.SeedOfferAsync(cancellation);
        var originalOrders = await lab.StartedAtAsync(MessagingLab.Orders, cancellation);
        var originalBroker = await lab.StartedAtAsync(MessagingLab.Broker, cancellation);
        try
        {
            await lab.ServiceAsync("stop", MessagingLab.Payments, cancellation);
            var order = await SagaLab.PlaceAsync(api, sku, owner, cancellation);
            await SagaLab.AwaitPublishedAsync(lab, order, MessageRoutes.AuthorizePayment, cancellation);
            await lab.ServiceAsync("stop", MessagingLab.Inventory, cancellation);
            await using var held = new DeferredOutbox(lab, MessagingLab.Inventory, order, MessageRoutes.StockCommitted);
            await held.InstallAsync(cancellation);
            await lab.RestoreAsync(MessagingLab.Payments);
            await SagaLab.AwaitPublishedAsync(lab, order, MessageRoutes.CommitStock, cancellation);
            var commit = await SagaLab.OutboxIdAsync(lab, MessagingLab.Orders, order, MessageRoutes.CommitStock, cancellation);
            await lab.RestoreAsync(MessagingLab.Inventory);
            await SagaLab.AwaitSqlAsync(lab, MessagingLab.Inventory, $"""
                SELECT "State" FROM public.reservations WHERE "OperationId" = '{order:D}'
                """, "Allocated", "Inventory did not allocate before cancellation.", cancellation);
            await lab.ServiceAsync("stop", MessagingLab.Inventory, cancellation);
            await lab.ServiceAsync("stop", MessagingLab.Payments, cancellation);
            await SagaLab.AssertHttpStateAsync(api, order, "Pending", owner, cancellation);
            Assert.Equal("0|1", await SagaLab.StockAsync(lab, sku, cancellation));
            Assert.Equal("Authorized|250|f", await SagaLab.PaymentAsync(lab, order, cancellation));

            await SagaLab.AssertCancellationAcceptedAsync(api, order, owner, cancellation);
            await SagaLab.AwaitPublishedAsync(lab, order, MessageRoutes.CloseStock, cancellation);
            await SagaLab.AwaitPublishedAsync(lab, order, MessageRoutes.ClosePayment, cancellation);
            await lab.ServiceAsync("stop", MessagingLab.Orders, cancellation);
            await lab.ServiceAsync("stop", MessagingLab.Broker, cancellation);
            await lab.RestoreAsync(MessagingLab.Broker);
            await lab.RestoreAsync(MessagingLab.Inventory);
            await lab.RestoreAsync(MessagingLab.Payments);
            await SagaLab.AwaitSqlAsync(lab, MessagingLab.Inventory, $"""
                SELECT "State" FROM public.reservations WHERE "OperationId" = '{order:D}'
                """, "Released", "Inventory did not compensate against the recovered broker.", cancellation);
            await SagaLab.AwaitSqlAsync(lab, MessagingLab.Payments, $"""
                SELECT "State" FROM public.payment_operations WHERE "OrderId" = '{order:D}'
                """, "Reversed", "Payments did not compensate against the recovered broker.", cancellation);
            await lab.RestoreAsync(MessagingLab.Orders);

            await SagaLab.AwaitStateAsync(lab, order, "Cancelled", cancellation);
            Assert.NotEqual(originalOrders, await lab.StartedAtAsync(MessagingLab.Orders, cancellation));
            Assert.NotEqual(originalBroker, await lab.StartedAtAsync(MessagingLab.Broker, cancellation));
            Assert.Equal("0|0", await SagaLab.StockAsync(lab, sku, cancellation));
            Assert.Equal("Reversed|250|t", await SagaLab.PaymentAsync(lab, order, cancellation));
            var response = await SagaLab.OutboxIdAsync(lab, MessagingLab.Inventory, order, MessageRoutes.StockCommitted, cancellation);
            await SagaLab.AllowPublishAsync(lab, MessagingLab.Inventory, response, cancellation);
            await SagaLab.AwaitResultAsync(lab, commit, MessageRoutes.StockCommitted, "committed", cancellation);
            await SagaLab.AssertHttpStateAsync(api, order, "Cancelled", owner, cancellation);
            Assert.DoesNotContain("OrderConfirmed", await SagaLab.HistoryAsync(api, order, owner, cancellation));
        }
        finally
        {
            await Task.WhenAll(lab.RestoreAsync(MessagingLab.Broker), lab.RestoreAsync(MessagingLab.Inventory),
                lab.RestoreAsync(MessagingLab.Payments), lab.RestoreAsync(MessagingLab.Orders));
        }
    }

    private static Task<string> ReversalTimeAsync(MessagingLab lab, Guid orderId, CancellationToken cancellationToken) =>
        SagaLab.ScalarAsync(lab, MessagingLab.Payments, $"""
            SELECT "ReversedAt" FROM public.payment_operations WHERE "OrderId" = '{orderId:D}'
            """, cancellationToken);

    private static async Task ExpireForwardBudgetAsync(MessagingLab lab, Guid order, CancellationToken cancellationToken)
    {
        // Bring each persisted deadline due while the live broker is stopped and observe the real timer worker.
        for (var attempt = 1; attempt <= 3; attempt++)
        {
            await lab.SqlAsync(MessagingLab.Orders, $"""
                UPDATE public.order_sagas SET "NextActionAt" = clock_timestamp() - interval '1 second'
                WHERE "OrderId" = '{order:D}' AND "Phase" = 'Reserving' AND "Attempts" = {attempt}
                """, cancellationToken);
            if (attempt < 3)
            {
                await SagaLab.AwaitSqlAsync(lab, MessagingLab.Orders, $"""
                    SELECT "Attempts" FROM public.order_sagas WHERE "OrderId" = '{order:D}' AND "Phase" = 'Reserving'
                    """, (attempt + 1).ToString(System.Globalization.CultureInfo.InvariantCulture),
                    "The saga worker did not handle the durable deadline.", cancellationToken);
            }
        }

        await SagaLab.AwaitStateAsync(lab, order, "Cancelling", cancellationToken);
    }
}
