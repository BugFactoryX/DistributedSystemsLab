namespace DistributedSystemsLab.IntegrationTests.Messaging;

[Collection("live lab services")]
public sealed class DistributedMessagingTests
{
    [Fact]
    public async Task PublishedMessagesAreRoutedAndDeliveryDuplicatesHaveOneBusinessEffectAsync()
    {
        var cancellation = TestContext.Current.CancellationToken;
        var lab = await MessagingLab.OpenAsync(cancellation);
        var sku = await lab.SeedOfferAsync(cancellation);
        var order = await AcceptAsync(lab, sku, cancellation);

        await AwaitReservationAsync(lab, order, cancellation);
        var messageId = await ReadCommandIdAsync(lab, order, cancellation);
        await lab.SqlAsync(MessagingLab.Orders, $"""
            UPDATE public.outbox SET "PublishedAt" = NULL, "NextAttemptAt" = NULL WHERE "Id" = '{messageId:D}'
            """, cancellation);

        await MessagingLab.UntilAsync("Inventory did not report the duplicate delivery.", async token =>
        {
            var logs = await lab.LogsAsync(MessagingLab.Inventory, token);
            return logs.Split('\n').Any(line => line.Contains(messageId.ToString("D"), StringComparison.Ordinal) &&
                line.Contains("returned Duplicate", StringComparison.Ordinal));
        }, cancellation);
        Assert.Equal("1", (await lab.SqlAsync(MessagingLab.Inventory, $"""
            SELECT count(*) FROM public.inbox WHERE "OrderId" = '{order:D}' AND "MessageType" = 'ReserveStock'
                AND "Id" = '{messageId:D}'
            """, cancellation)).Trim());
        await AssertSingleReservationAsync(lab, order, sku, cancellation);
    }

    [Fact]
    public async Task PaymentsCommitsTheAuthorizationAndReturnsAnOwnedEventAsync()
    {
        var cancellation = TestContext.Current.CancellationToken;
        var lab = await MessagingLab.OpenAsync(cancellation);
        var sku = await lab.SeedOfferAsync(cancellation);
        var order = await AcceptAsync(lab, sku, cancellation);
        await MessagingLab.UntilAsync("Orders did not observe the genuine Payments event.", async token =>
            (await lab.SqlAsync(MessagingLab.Orders, $"""
                SELECT count(*) FROM public.inbox WHERE "OrderId" = '{order:D}' AND "MessageType" = 'PaymentAuthorized'
                """, token)).Trim() == "1", cancellation);
        var operation = Guid.Parse((await lab.SqlAsync(MessagingLab.Orders, $"""
            SELECT "Payload"->>'operationId' FROM public.outbox
            WHERE "OrderId" = '{order:D}' AND "MessageType" = 'AuthorizePayment'
            ORDER BY "OccurredAt", "Id" LIMIT 1
            """, cancellation)).Trim());
        Assert.Equal($"Authorized|{operation:D}", (await lab.SqlAsync(MessagingLab.Payments, $"""
            SELECT "State", "OperationId" FROM public.payment_operations WHERE "OrderId" = '{order:D}'
            """, cancellation)).Trim());
        var foreignOrder = await AcceptAsync(lab, sku, cancellation);
        var dead = DeadLetters(await lab.BrokerQueuesAsync(cancellation), "lab.payments.dead");
        await lab.SqlAsync(MessagingLab.Orders, $$"""
            INSERT INTO public.outbox ("Id", "OrderId", "MessageType", "SchemaVersion", "OccurredAt", "Payload")
            VALUES ('{{Guid.NewGuid():D}}', '{{foreignOrder:D}}', 'AuthorizePayment', 1, now(),
                '{"orderId":"{{foreignOrder:D}}","operationId":"{{operation:D}}","amountMinor":250,"currency":"USD"}')
            """, cancellation);
        await MessagingLab.UntilAsync("Payments did not reject an operation belonging to another order.", async token =>
            DeadLetters(await lab.BrokerQueuesAsync(token), "lab.payments.dead") == dead + 1, cancellation);
        Assert.Equal(order.ToString("D"), (await lab.SqlAsync(MessagingLab.Payments, $"""
            SELECT "OrderId" FROM public.payment_operations WHERE "OperationId" = '{operation:D}'
            """, cancellation)).Trim());
        Assert.Equal("0", (await lab.SqlAsync(MessagingLab.Orders, $"""
            SELECT count(*) FROM public.inbox WHERE "OrderId" = '{foreignOrder:D}' AND "MessageType" = 'PaymentAuthorized'
                AND "OperationId" = '{operation:D}'
            """, cancellation)).Trim());
    }

    [Fact]
    public async Task OrdersDeadLettersResultsWithAnInvalidOutcomeOrOriginatingCommandAsync()
    {
        var cancellation = TestContext.Current.CancellationToken;
        var lab = await MessagingLab.OpenAsync(cancellation);
        var sku = await lab.SeedOfferAsync(cancellation);
        var order = await AcceptAsync(lab, sku, cancellation);
        await AwaitReservationAsync(lab, order, cancellation);
        var cause = await ReadCommandIdAsync(lab, order, cancellation);
        var ambiguous = Guid.NewGuid();
        var dead = DeadLetters(await lab.BrokerQueuesAsync(cancellation), "lab.orders.dead");
        await lab.SqlAsync(MessagingLab.Inventory, $$"""
            INSERT INTO public.outbox ("Id", "OrderId", "MessageType", "SchemaVersion", "OccurredAt", "Payload", "CausationId", "Attempts")
            VALUES ('{{Guid.NewGuid():D}}', '{{order:D}}', 'StockReserved', 1, now(),
                '{"orderId":"{{order:D}}","operationId":"{{order:D}}","outcome":"declined"}', '{{cause:D}}', 0),
                   ('{{Guid.NewGuid():D}}', '{{order:D}}', 'StockReserved', 1, now(),
                '{"orderId":"{{order:D}}","operationId":"{{order:D}}","outcome":"reserved"}', '{{Guid.NewGuid():D}}', 0),
                   ('{{ambiguous:D}}', '{{order:D}}', 'StockReserved', 1, now(),
                '{"orderId":"{{order:D}}","OperationId":"{{Guid.NewGuid():D}}","operationId":"{{order:D}}","outcome":"reserved"}', '{{cause:D}}', 0)
            """, cancellation);
        await MessagingLab.UntilAsync("Orders did not dead-letter all invalid business events.", async token =>
            DeadLetters(await lab.BrokerQueuesAsync(token), "lab.orders.dead") == dead + 3, cancellation);
        Assert.Equal("0", (await lab.SqlAsync(MessagingLab.Orders, $"""
            SELECT count(*) FROM public.inbox WHERE "Id" = '{ambiguous:D}'
            """, cancellation)).Trim());
        await AwaitReservationAsync(lab, order, cancellation);
    }

    [Fact]
    public async Task AmqpPreservesTraceAndCausationAndDropsOversizedOptionalTraceStateAsync()
    {
        var cancellation = TestContext.Current.CancellationToken;
        var lab = await MessagingLab.OpenAsync(cancellation);
        var sku = await lab.SeedOfferAsync(cancellation);
        using var trace = new Activity("lab.messaging.test").SetIdFormat(ActivityIdFormat.W3C).Start();
        var order = await AcceptWhileBrokerUnavailableAndStopRelayAsync(lab, sku, cancellation);
        trace.Stop();
        var fixture = MessagingLab.NewFixtureName();
        try
        {
            await lab.StartFaultAsync(fixture, MessagingLab.Orders, "OversizedTraceState", order, cancellation);
            await AwaitPublishedAsync(lab, order, cancellation);
            await AwaitReservationAsync(lab, order, cancellation);
            var messageId = await ReadCommandIdAsync(lab, order, cancellation);
            var traceId = trace.TraceId.ToHexString();
            Assert.Equal("1", (await lab.SqlAsync(MessagingLab.Orders, $"""
                SELECT count(*) FROM public.inbox WHERE "OrderId" = '{order:D}' AND "MessageType" = 'StockReserved'
                  AND "Envelope"->>'causationid' = '{messageId:D}' AND "Envelope"->>'traceparent' LIKE '%{traceId}%'
                  AND NOT ("Envelope" ? 'tracestate')
                """, cancellation)).Trim());
            var receivedLogs = await lab.LogsAsync(MessagingLab.Inventory, cancellation);
            Assert.True(receivedLogs.Split('\n').Any(line => line.Contains(traceId, StringComparison.Ordinal) &&
                line.Contains(messageId.ToString("D"), StringComparison.Ordinal)), "The Inventory consumer did not record the checkout trace.");
        }
        finally
        {
            await lab.RestoreAsync(MessagingLab.Orders, fixture);
        }
    }

    [Fact]
    public async Task TwoLiveRelaysCanProcessDifferentRowsWhileOneClaimIsHeldAsync()
    {
        var cancellation = TestContext.Current.CancellationToken;
        var lab = await MessagingLab.OpenAsync(cancellation);
        var sku = await lab.SeedOfferAsync(cancellation);
        var orders = await AcceptPendingWhileBrokerUnavailableAsync(lab, sku, 2, cancellation);
        var first = orders[0];
        var second = orders[1];
        var fixture = MessagingLab.NewFixtureName();
        try
        {
            await lab.StartFaultAsync(fixture, MessagingLab.Orders, "HoldRelayClaim", first, cancellation, peerOrder: second);
            await MessagingLab.UntilAsync("The competing relay did not acquire the initial lease.", async token =>
                (await lab.FaultLogsAsync(fixture, token)).Contains("holding-claim", StringComparison.Ordinal), cancellation);
            await lab.StartExistingAsync(MessagingLab.Orders, cancellation);
            await AwaitPublishedAsync(lab, second, cancellation);
            var normalLogs = await lab.LogsAsync(MessagingLab.Orders, cancellation);
            Assert.True(normalLogs.Split('\n').Any(line => line.Contains(second.ToString("D"), StringComparison.Ordinal) &&
                line.Contains("returned confirmed", StringComparison.Ordinal)), "The normal relay did not publish the other eligible row.");
            await AwaitPublishedAsync(lab, first, cancellation);
            var fixtureLogs = await lab.FaultLogsAsync(fixture, cancellation);
            Assert.DoesNotContain("fixture-wait-elapsed", fixtureLogs, StringComparison.Ordinal);
            Assert.True(fixtureLogs.Split('\n').Any(line => line.Contains(first.ToString("D"), StringComparison.Ordinal) &&
                line.Contains("returned confirmed", StringComparison.Ordinal)), "The competing relay lost the held lease.");
            Assert.Equal("t", (await lab.SqlAsync(MessagingLab.Orders, $"""
                SELECT second."PublishedAt" < first."PublishedAt"
                FROM public.outbox AS first, public.outbox AS second
                WHERE first."OrderId" = '{first:D}' AND second."OrderId" = '{second:D}'
                    AND first."MessageType" = 'ReserveStock' AND second."MessageType" = 'ReserveStock'
                    AND first."CausationId" IS NULL AND second."CausationId" IS NULL
                """, cancellation)).Trim());
            await AwaitReservationAsync(lab, first, cancellation);
            await AwaitReservationAsync(lab, second, cancellation);
            Assert.Equal("2", (await lab.SqlAsync(MessagingLab.Inventory, $"""
                SELECT "Reserved" + "Allocated" FROM public.stock WHERE "Sku" = '{sku}'
                """, cancellation)).Trim());
        }
        finally
        {
            await lab.RestoreAsync(MessagingLab.Orders, fixture);
        }
    }

    [Fact]
    public async Task AnUnobservedPublisherConfirmationProducesASafeDuplicateOnTheRealBrokerAsync()
    {
        var cancellation = TestContext.Current.CancellationToken;
        var lab = await MessagingLab.OpenAsync(cancellation);
        var sku = await lab.SeedOfferAsync(cancellation);
        var order = await AcceptWhileBrokerUnavailableAndStopRelayAsync(lab, sku, cancellation);
        var fixture = MessagingLab.NewFixtureName();
        try
        {
            var messageId = await ReadCommandIdAsync(lab, order, cancellation);
            await lab.StartFaultAsync(fixture, MessagingLab.Orders, "PublisherConfirmationUnobserved", order, cancellation);
            await AwaitPublishedAsync(lab, order, cancellation);
            Assert.Contains("returned confirm-uncertain", await lab.FaultLogsAsync(fixture, cancellation), StringComparison.Ordinal);
            await AwaitReservationAsync(lab, order, cancellation);
            await MessagingLab.UntilAsync("Both real publishes were not observed under one stable message identity.", async token =>
                (await lab.LogsAsync(MessagingLab.Inventory, token)).Split('\n').Any(line =>
                    line.Contains(messageId.ToString("D"), StringComparison.Ordinal) && line.Contains("returned Duplicate", StringComparison.Ordinal)),
                cancellation);
            await AssertSingleReservationAsync(lab, order, sku, cancellation);
        }
        finally
        {
            await lab.RestoreAsync(MessagingLab.Orders, fixture);
        }
    }

    [Fact]
    public async Task AnExitAfterInboxCommitBeforeAcknowledgementRedeliversWithoutRepeatingStockEffectsAsync()
    {
        var cancellation = TestContext.Current.CancellationToken;
        var lab = await MessagingLab.OpenAsync(cancellation);
        var sku = await lab.SeedOfferAsync(cancellation);
        var fixture = MessagingLab.NewFixtureName();
        Guid order;
        try
        {
            await lab.ServiceAsync("stop", MessagingLab.Inventory, cancellation);
            order = await AcceptAsync(lab, sku, cancellation);
            await lab.StartFaultAsync(fixture, MessagingLab.Inventory, "ConsumerExitAfterCommit", order, cancellation);
            await MessagingLab.UntilAsync("The Inventory fixture did not exit immediately after the owner commit.", async token =>
                (await lab.FaultExitAsync(fixture, token)).Trim() == "exited|72", cancellation);
            await AssertSingleReservationAsync(lab, order, sku, cancellation);
        }
        finally
        {
            await lab.RestoreAsync(MessagingLab.Inventory, fixture);
        }

        await AwaitReservationAsync(lab, order, cancellation);
        var messageId = await ReadCommandIdAsync(lab, order, cancellation);
        await MessagingLab.UntilAsync("The normal Inventory consumer did not observe the broker redelivery.", async token =>
            (await lab.LogsAsync(MessagingLab.Inventory, token)).Split('\n').Any(line =>
                line.Contains(messageId.ToString("D"), StringComparison.Ordinal) && line.Contains("returned Duplicate", StringComparison.Ordinal)),
            cancellation);
        await AssertSingleReservationAsync(lab, order, sku, cancellation);
    }

    [Fact]
    public async Task AnUnrecordedConfirmationRecoversTheExpiredLeaseAfterRelayRestartAsync()
    {
        var cancellation = TestContext.Current.CancellationToken;
        var lab = await MessagingLab.OpenAsync(cancellation);
        var sku = await lab.SeedOfferAsync(cancellation);
        var order = await AcceptWhileBrokerUnavailableAndStopRelayAsync(lab, sku, cancellation);
        var fixture = MessagingLab.NewFixtureName();
        try
        {
            await lab.StartFaultAsync(fixture, MessagingLab.Orders, "PublisherExitBeforeRecordingConfirmation", order, cancellation);
            await MessagingLab.UntilAsync("The publisher did not exit at the confirmation boundary.", async token =>
                (await lab.FaultExitAsync(fixture, token)).Trim() == "exited|73", cancellation);
            var unrecorded = (await lab.SqlAsync(MessagingLab.Orders, $"""
                SELECT count(*) FROM public.outbox WHERE "OrderId" = '{order:D}'
                  AND "MessageType" = 'ReserveStock' AND "CausationId" IS NULL
                  AND "PublishedAt" IS NULL AND "LeaseId" IS NOT NULL AND "Attempts" > 0
                """, cancellation)).Trim();
            Assert.Equal("1", unrecorded);
        }
        finally
        {
            await lab.RestoreAsync(MessagingLab.Orders, fixture);
        }

        await AwaitReservationAsync(lab, order, cancellation);
        await MessagingLab.UntilAsync("The restarted publisher did not retry the same outbox message.", async token =>
            (await lab.SqlAsync(MessagingLab.Orders, $"""
                SELECT count(*) FROM public.outbox WHERE "OrderId" = '{order:D}'
                    AND "MessageType" = 'ReserveStock' AND "CausationId" IS NULL
                    AND "PublishedAt" IS NOT NULL AND "Attempts" >= 2 AND "LeaseId" IS NULL
                """, token)).Trim() == "1", cancellation);
        await AssertSingleReservationAsync(lab, order, sku, cancellation);
    }

    [Fact]
    public async Task AnUnroutablePublishIsRetriedWithTheSameOutboxRecordAsync()
    {
        var cancellation = TestContext.Current.CancellationToken;
        var lab = await MessagingLab.OpenAsync(cancellation);
        var sku = await lab.SeedOfferAsync(cancellation);
        var order = await AcceptWhileBrokerUnavailableAndStopRelayAsync(lab, sku, cancellation);
        var fixture = MessagingLab.NewFixtureName();
        try
        {
            await lab.StartFaultAsync(fixture, MessagingLab.Orders, "UnroutableFirstPublish", order, cancellation);
            await MessagingLab.UntilAsync("The producer did not observe the real broker return.", async token =>
                (await lab.FaultLogsAsync(fixture, token)).Contains("returned unroutable", StringComparison.Ordinal), cancellation);
            await MessagingLab.UntilAsync("The returned message did not publish on its next valid route.", async token =>
                (await lab.SqlAsync(MessagingLab.Orders, $"""
                    SELECT count(*) FROM public.outbox WHERE "OrderId" = '{order:D}'
                        AND "MessageType" = 'ReserveStock' AND "CausationId" IS NULL
                        AND "PublishedAt" IS NOT NULL AND "Attempts" >= 2
                    """, token)).Trim() == "1", cancellation);
        }
        finally
        {
            await lab.RestoreAsync(MessagingLab.Orders, fixture);
        }

        await AwaitReservationAsync(lab, order, cancellation);
        await AssertSingleReservationAsync(lab, order, sku, cancellation);
    }

    [Fact]
    public async Task InvalidDeliveryReachesTheDurableDeadLetterQueueWithoutAStockEffectAsync()
    {
        var cancellation = TestContext.Current.CancellationToken;
        var lab = await MessagingLab.OpenAsync(cancellation);
        var sku = await lab.SeedOfferAsync(cancellation);
        var before = DeadLetters(await lab.BrokerQueuesAsync(cancellation));
        var order = await AcceptWhileBrokerUnavailableAndStopRelayAsync(lab, sku, cancellation);
        var fixture = MessagingLab.NewFixtureName();
        try
        {
            // The fault corrupts every command for this order. Isolate the original delivery from saga retries.
            var suspended = await lab.SqlAsync(MessagingLab.Orders, $"""
                UPDATE public.order_sagas SET "NextActionAt" = clock_timestamp() + interval '10 minutes'
                WHERE "OrderId" = '{order:D}' AND "Phase" = 'Reserving' AND "Attempts" = 1
                RETURNING "OrderId"
                """, cancellation);
            Assert.Equal(order.ToString("D"), suspended.Trim());
            await lab.StartFaultAsync(fixture, MessagingLab.Orders, "MalformedCommand", order, cancellation);
            await AwaitPublishedAsync(lab, order, cancellation);
            await MessagingLab.UntilAsync("The real RabbitMQ dead-letter queue did not retain the malformed delivery.", async token =>
                DeadLetters(await lab.BrokerQueuesAsync(token)) == before + 1, cancellation);
            Assert.Equal("0", (await lab.SqlAsync(MessagingLab.Inventory, $"""
                SELECT count(*) FROM public.inbox WHERE "OrderId" = '{order:D}'
                """, cancellation)).Trim());
            Assert.Equal("0", (await lab.SqlAsync(MessagingLab.Inventory, $"""
                SELECT count(*) FROM public.reservations WHERE "OperationId" = '{order:D}'
                """, cancellation)).Trim());
            Assert.Equal("0", (await lab.SqlAsync(MessagingLab.Inventory, $"""
                SELECT "Reserved" + "Allocated" FROM public.stock WHERE "Sku" = '{sku}'
                """, cancellation)).Trim());
        }
        finally
        {
            try
            {
                await lab.RestoreAsync(MessagingLab.Orders, fixture);
            }
            finally
            {
                using var cleanup = new CancellationTokenSource(TimeSpan.FromSeconds(45));
                await lab.SqlAsync(MessagingLab.Orders, $"""
                    UPDATE public.order_sagas SET "NextActionAt" = clock_timestamp()
                    WHERE "OrderId" = '{order:D}' AND "Phase" = 'Reserving' AND "Attempts" = 1
                        AND "NextActionAt" > clock_timestamp() + interval '1 minute'
                    """, cleanup.Token);
            }
        }
    }

    [Fact]
    public async Task AFailedBusinessWriteRollsBackTheInboxAndRetriesAfterPermissionRecoveryAsync()
    {
        var cancellation = TestContext.Current.CancellationToken;
        var lab = await MessagingLab.OpenAsync(cancellation);
        var sku = await lab.SeedOfferAsync(cancellation);
        Guid order;
        try
        {
            await lab.SqlAsync(MessagingLab.Inventory,
                "REVOKE INSERT ON TABLE public.reservations FROM inventory_runtime", cancellation);
            order = await AcceptAsync(lab, sku, cancellation);
            var messageId = await ReadCommandIdAsync(lab, order, cancellation);
            await MessagingLab.UntilAsync("The failed transaction did not retain a delayed retry.", async token =>
                (await lab.SqlAsync(MessagingLab.Inventory, $"""
                    SELECT count(*) FROM public.inbox_retries WHERE "Id" = '{messageId:D}'
                    """, token)).Trim() == "1", cancellation);
            Assert.Equal("0", (await lab.SqlAsync(MessagingLab.Inventory, $"""
                SELECT count(*) FROM public.inbox WHERE "OrderId" = '{order:D}'
                """, cancellation)).Trim());
            Assert.Equal("0", (await lab.SqlAsync(MessagingLab.Inventory, $"""
                SELECT "Reserved" FROM public.stock WHERE "Sku" = '{sku}'
                """, cancellation)).Trim());
            Assert.Equal("0", (await lab.SqlAsync(MessagingLab.Inventory, $"""
                SELECT count(*) FROM public.outbox WHERE "OrderId" = '{order:D}'
                """, cancellation)).Trim());
        }
        finally
        {
            using var cleanup = new CancellationTokenSource(TimeSpan.FromSeconds(45));
            await lab.SqlAsync(MessagingLab.Inventory,
                "GRANT INSERT ON TABLE public.reservations TO inventory_runtime", cleanup.Token);
        }

        await AwaitReservationAsync(lab, order, cancellation);
        await AssertSingleReservationAsync(lab, order, sku, cancellation);
    }

    [Fact]
    public async Task TheRunningRelayReconnectsAfterRabbitMqReturnsAsync()
    {
        var cancellation = TestContext.Current.CancellationToken;
        var lab = await MessagingLab.OpenAsync(cancellation);
        var sku = await lab.SeedOfferAsync(cancellation);
        var relay = await lab.StartedAtAsync(MessagingLab.Orders, cancellation);
        Guid order;
        try
        {
            await lab.ServiceAsync("stop", MessagingLab.Broker, cancellation);
            order = await AcceptAsync(lab, sku, cancellation);
            Assert.Equal("1", (await lab.SqlAsync(MessagingLab.Orders, $"""
                SELECT count(*) FROM public.outbox WHERE "OrderId" = '{order:D}' AND "PublishedAt" IS NULL
                """, cancellation)).Trim());
        }
        finally
        {
            await lab.RestoreAsync(MessagingLab.Broker);
        }

        await AwaitPublishedAsync(lab, order, cancellation);
        await AwaitReservationAsync(lab, order, cancellation);
        Assert.Equal(relay, await lab.StartedAtAsync(MessagingLab.Orders, cancellation));
        await AssertSingleReservationAsync(lab, order, sku, cancellation);
    }

    [Fact]
    public async Task CommittedMessagesRecoverAfterPostgreSqlIsUnavailableAsync()
    {
        var cancellation = TestContext.Current.CancellationToken;
        var lab = await MessagingLab.OpenAsync(cancellation);
        var sku = await lab.SeedOfferAsync(cancellation);
        var ordersStarted = await lab.StartedAtAsync(MessagingLab.Orders, cancellation);
        var paymentsStarted = await lab.StartedAtAsync(MessagingLab.Payments, cancellation);
        string inventoryStarted;
        Guid order;
        try
        {
            await lab.ServiceAsync("stop", MessagingLab.Inventory, cancellation);
            order = await AcceptAsync(lab, sku, cancellation);
            await AwaitPublishedAsync(lab, order, cancellation);
            await lab.ServiceAsync("pause", MessagingLab.Postgres, cancellation);
            await lab.StartExistingAsync(MessagingLab.Inventory, cancellation);
            inventoryStarted = await lab.StartedAtAsync(MessagingLab.Inventory, cancellation);
            await MessagingLab.UntilAsync("The Inventory consumer did not observe the PostgreSQL outage.", async token =>
                (await lab.LogsAsync(MessagingLab.Inventory, token)).Contains("returned store-unavailable", StringComparison.Ordinal),
                cancellation);
        }
        finally
        {
            try
            {
                await lab.ResumeAsync(MessagingLab.Postgres);
            }
            finally
            {
                await lab.RestoreAsync(MessagingLab.Inventory);
            }
        }

        await AwaitReservationAsync(lab, order, cancellation);
        await AssertSingleReservationAsync(lab, order, sku, cancellation);
        Assert.Equal(ordersStarted, await lab.StartedAtAsync(MessagingLab.Orders, cancellation));
        Assert.Equal(paymentsStarted, await lab.StartedAtAsync(MessagingLab.Payments, cancellation));
        Assert.Equal(inventoryStarted, await lab.StartedAtAsync(MessagingLab.Inventory, cancellation));
    }

    private static async Task<Guid> AcceptWhileBrokerUnavailableAndStopRelayAsync(
        MessagingLab lab, string sku, CancellationToken cancellationToken)
    {
        return Assert.Single(await AcceptPendingWhileBrokerUnavailableAsync(lab, sku, 1, cancellationToken));
    }

    private static async Task<List<Guid>> AcceptPendingWhileBrokerUnavailableAsync(
        MessagingLab lab, string sku, int count, CancellationToken cancellationToken)
    {
        try
        {
            await lab.ServiceAsync("stop", MessagingLab.Broker, cancellationToken);
            List<Guid> orders = [];
            for (var index = 0; index < count; index++)
            {
                orders.Add(await AcceptAsync(lab, sku, cancellationToken));
            }

            await lab.ServiceAsync("stop", MessagingLab.Orders, cancellationToken);
            foreach (var order in orders)
            {
                var pending = (await lab.SqlAsync(MessagingLab.Orders, $"""
                    SELECT count(*) FROM public.outbox WHERE "OrderId" = '{order:D}' AND "PublishedAt" IS NULL
                    """, cancellationToken)).Trim();
                Assert.Equal("1", pending);
            }

            await lab.RestoreAsync(MessagingLab.Broker);
            return orders;
        }
        catch
        {
            try
            {
                await lab.RestoreAsync(MessagingLab.Broker);
            }
            finally
            {
                await lab.RestoreAsync(MessagingLab.Orders);
            }

            throw;
        }
    }

    private static async Task<Guid> AcceptAsync(MessagingLab lab, string sku, CancellationToken cancellationToken)
    {
        using var api = new LabApi(lab.Environment);
        var token = await api.TokenAsync("lab-orders", "orders_automation", cancellationToken);
        using var response = await api.PlaceAsync(Guid.NewGuid().ToString("N"), sku, 1, token, cancellationToken);
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        using var receipt = await LabApi.ReadAsync(response, cancellationToken);
        return receipt.RootElement.GetProperty("orderId").GetGuid();
    }

    private static Task AwaitReservationAsync(MessagingLab lab, Guid order, CancellationToken cancellationToken) =>
        MessagingLab.UntilAsync("The Orders inbox did not observe the confirmed StockReserved event.", async token =>
            (await lab.SqlAsync(MessagingLab.Orders, $"""
                SELECT EXISTS(SELECT 1 FROM public.inbox WHERE "OrderId" = '{order:D}' AND "MessageType" = 'StockReserved')
                """, token)).Trim() == "t", cancellationToken);

    private static Task AwaitPublishedAsync(MessagingLab lab, Guid order, CancellationToken cancellationToken) =>
        MessagingLab.UntilAsync("The Orders relay did not confirm the reservation command.", async token =>
            (await lab.SqlAsync(MessagingLab.Orders, $"""
                SELECT count(*) FROM public.outbox WHERE "OrderId" = '{order:D}'
                    AND "MessageType" = 'ReserveStock' AND "CausationId" IS NULL AND "PublishedAt" IS NOT NULL
                """, token)).Trim() == "1", cancellationToken);

    private static async Task AssertSingleReservationAsync(MessagingLab lab, Guid order, string sku, CancellationToken cancellationToken)
    {
        var outcome = (await lab.SqlAsync(MessagingLab.Inventory, $"""
            SELECT "State" FROM public.reservations WHERE "OperationId" = '{order:D}'
            """, cancellationToken)).Trim();
        var assigned = (await lab.SqlAsync(MessagingLab.Inventory, $"""
            SELECT "Reserved" + "Allocated" FROM public.stock WHERE "Sku" = '{sku}'
            """, cancellationToken)).Trim();
        Assert.True(outcome is "Reserved" or "Allocated", $"Unexpected reservation state {outcome}.");
        Assert.Equal("1", assigned);
    }

    private static async Task<Guid> ReadCommandIdAsync(MessagingLab lab, Guid order, CancellationToken cancellationToken)
    {
        return Guid.Parse((await lab.SqlAsync(MessagingLab.Orders, $"""
            SELECT "Id" FROM public.outbox WHERE "OrderId" = '{order:D}' AND "MessageType" = 'ReserveStock'
                AND "CausationId" IS NULL
            """, cancellationToken)).Trim());
    }

    private static int DeadLetters(string queues, string queue = "lab.inventory.dead")
    {
        var entry = Assert.Single(queues.Split('\n').Select(line => line.Trim()),
            line => line.StartsWith(queue + "\t", StringComparison.Ordinal));
        return int.Parse(entry.Split('\t')[1], System.Globalization.CultureInfo.InvariantCulture);
    }
}
