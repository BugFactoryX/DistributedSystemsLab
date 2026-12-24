namespace DistributedSystemsLab.IntegrationTests.Core;

[Collection("PostgreSQL fixtures")]
public sealed class CoreServiceTests(CorePostgresFixture postgres) : IClassFixture<CorePostgresFixture>
{
    [Theory]
    [InlineData("orders", "inventory", "orders", true, false)]
    [InlineData("inventory", "payments", "stock", false, true)]
    [InlineData("payments", "orders", "payment_operations", true, true)]
    public async Task MigrationIsAppliedByOwnerAndCannotBeChangedByRuntimeAsync(
        string service, string foreignService, string businessTable, bool canInsert, bool canUpdate)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var migrator = new NpgsqlConnection(postgres.ConnectionString(service, migrate: true));
        await migrator.OpenAsync(cancellationToken);
        await using var history = new NpgsqlCommand(
            """SELECT "MigrationId" FROM migration."__EFMigrationsHistory" """, migrator);
        var migrations = new List<string>();
        await using (var historyRows = await history.ExecuteReaderAsync(cancellationToken))
        {
            while (await historyRows.ReadAsync(cancellationToken))
            {
                migrations.Add(historyRows.GetString(0));
            }
        }

        var initialName = "_Initial" + char.ToUpperInvariant(service[0]) + service[1..];
        Assert.Contains(migrations, name => name.EndsWith(initialName, StringComparison.Ordinal));
        if (service == "orders")
        {
            Assert.Contains(migrations, name => name.EndsWith("_RequirePayableOrders", StringComparison.Ordinal));
            Assert.Contains(migrations, name => name.EndsWith("_DurableOrderSaga", StringComparison.Ordinal));
        }

        Assert.Contains(migrations, name => name.EndsWith("_RestrictRuntimePrivileges", StringComparison.Ordinal));

        await using var runtime = new NpgsqlConnection(postgres.ConnectionString(service, migrate: false));
        await runtime.OpenAsync(cancellationToken);
        await using var grants = new NpgsqlCommand("""
            SELECT current_database(), current_user, has_table_privilege(@business_table, 'SELECT'),
                has_table_privilege(@business_table, 'INSERT'), has_table_privilege(@business_table, 'UPDATE'),
                has_schema_privilege('public', 'CREATE')
            """, runtime);
        grants.Parameters.AddWithValue("business_table", "public." + businessTable);
        await using (var row = await grants.ExecuteReaderAsync(cancellationToken))
        {
            Assert.True(await row.ReadAsync(cancellationToken));
            Assert.Equal(service, row.GetString(0));
            Assert.Equal(service + "_runtime", row.GetString(1));
            Assert.True(row.GetBoolean(2));
            Assert.Equal(canInsert, row.GetBoolean(3));
            Assert.Equal(canUpdate, row.GetBoolean(4));
            Assert.False(row.GetBoolean(5));
        }

        await using var deniedHistory = new NpgsqlCommand(history.CommandText, runtime);
        var accessDenied = await Assert.ThrowsAsync<PostgresException>(() => deniedHistory.ExecuteScalarAsync(cancellationToken));
        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, accessDenied.SqlState);
        await AssertDeniedAsync(runtime, $"DELETE FROM public.{businessTable} WHERE false", cancellationToken);
        if (service == "orders")
        {
            await AssertDeniedAsync(runtime, """UPDATE offers SET "UnitPriceMinor" = 1 WHERE false""", cancellationToken);
            await AssertDeniedAsync(runtime, """UPDATE orders SET "TotalMinor" = 1 WHERE false""", cancellationToken);
            await AssertDeniedAsync(runtime, """UPDATE order_sagas SET "OrderId" = gen_random_uuid() WHERE false""", cancellationToken);
            await AssertDeniedAsync(runtime, """DELETE FROM order_saga_history WHERE false""", cancellationToken);
            await AssertDeniedAsync(runtime, """UPDATE outbox SET "SchemaVersion" = 1 WHERE false""", cancellationToken);
            await AssertDeniedAsync(runtime, """UPDATE outbox SET "Payload" = '{}'::jsonb WHERE false""", cancellationToken);
            await using var outboxRead = new NpgsqlCommand("SELECT count(*) FROM outbox WHERE false", runtime);
            Assert.Equal(0L, await outboxRead.ExecuteScalarAsync(cancellationToken));
            await using var stateGrant = new NpgsqlCommand(
                "SELECT has_column_privilege('public.orders', 'State', 'UPDATE')", runtime);
            Assert.Equal(true, await stateGrant.ExecuteScalarAsync(cancellationToken));
        }

        var crossBoundary = new NpgsqlConnectionStringBuilder(postgres.ConnectionString(service, migrate: false))
        {
            Database = foreignService
        };
        await using var foreign = new NpgsqlConnection(crossBoundary.ConnectionString);
        var wrongDatabase = await Assert.ThrowsAsync<PostgresException>(() => foreign.OpenAsync(cancellationToken));
        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, wrongDatabase.SqlState);
    }

    [Fact]
    public async Task ConcurrentEquivalentOrdersReplayExactlyOneReceiptAndOutboxCommandAsync()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var caller = "learner-" + Guid.NewGuid().ToString("N");
        var request = new OrderRequest(caller, "retry", [new("LAB-BOOK", 2), new("LAB-PEN", 1)]);
        var orders = CreateOrders();
        var pending = Enumerable.Range(0, 12).Select(attempt => orders.AcceptAsync(
            attempt % 2 == 0 ? request : request with { Items = [.. request.Items.Reverse()] }, cancellationToken));
        var responses = await Task.WhenAll(pending);
        var original = Assert.IsType<OrderReceipt>(responses[0].Receipt);
        Assert.All(responses, response =>
        {
            Assert.Equal(OrderOutcome.Accepted, response.Outcome);
            Assert.Equal(original, response.Receipt);
        });
        Assert.Equal(2750, original.TotalMinor);
        Assert.Equal("USD", original.Currency);

        var conflicting = await CreateOrders().AcceptAsync(
            request with { Items = [new("LAB-BOOK", 3), new("LAB-PEN", 1)] }, cancellationToken);
        Assert.Equal(OrderOutcome.Conflict, conflicting.Outcome);
        Assert.Null(conflicting.Receipt);
        var otherCaller = await CreateOrders().AcceptAsync(request with { CallerId = caller + "-other" }, cancellationToken);
        Assert.NotEqual(original.OrderId, Assert.IsType<OrderReceipt>(otherCaller.Receipt).OrderId);

        await using var database = postgres.Orders(migrate: true).CreateDbContext();
        var storedKey = await database.Idempotency.SingleAsync(item => item.CallerId == caller, cancellationToken);
        Assert.Equal(original.OrderId, storedKey.OrderId);
        var order = await database.Orders.Include(record => record.Lines)
            .SingleAsync(record => record.Id == original.OrderId, cancellationToken);
        Assert.Equal(OrderState.Pending, order.State);
        Assert.Equal(1250, Assert.Single(order.Lines, line => line.Sku == "LAB-BOOK").UnitPriceMinor);
        var message = await database.Outbox.SingleAsync(item => item.OrderId == order.Id, cancellationToken);
        Assert.Equal(OutboxMessage.ReserveStock, message.MessageType);
        Assert.Equal(1, message.SchemaVersion);
        using var payload = JsonDocument.Parse(message.Payload);
        Assert.Equal(order.Id, payload.RootElement.GetProperty("OperationId").GetGuid());
    }

    [Fact]
    public async Task ConcurrentDistinctOrdersUsingOneKeyLeaveOnlyOneOutboxCommandAsync()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var caller = "conflict-" + Guid.NewGuid().ToString("N");
        var request = new OrderRequest(caller, "same-key", [new("LAB-BOOK", 1)]);
        var responses = await Task.WhenAll(CreateOrders().AcceptAsync(request, cancellationToken),
            CreateOrders().AcceptAsync(request with { Items = [new("LAB-BOOK", 3)] }, cancellationToken));
        var accepted = Assert.Single(responses, response => response.Outcome == OrderOutcome.Accepted);
        Assert.Single(responses, response => response.Outcome == OrderOutcome.Conflict);
        var orderId = Assert.IsType<OrderReceipt>(accepted.Receipt).OrderId;
        await using var database = postgres.Orders(migrate: true).CreateDbContext();
        Assert.Single(await database.Idempotency.Where(entry => entry.CallerId == caller).ToListAsync(cancellationToken));
        Assert.Single(await database.Outbox.Where(message => message.OrderId == orderId).ToListAsync(cancellationToken));
    }

    [Fact]
    public async Task AcceptanceEmitsCorrelatedSignalsWithoutTheCallerOrIdempotencyKeyAsync()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        const string serviceName = "DistributedSystemsLab.Orders";
        const string caller = "sensitive-fixture-caller";
        const string idempotencyKey = "sensitive-fixture-idempotency-key";
        Activity? completed = null;
        using var tracing = new ActivityListener
        {
            ShouldListenTo = source => source.Name == serviceName,
            Sample = (ref _) => ActivitySamplingResult.AllData,
            ActivityStopped = activity => completed = activity
        };
        ActivitySource.AddActivityListener(tracing);

        var count = 0L;
        using var metrics = new MeterListener();
        metrics.InstrumentPublished = (instrument, listener) =>
        {
            if (instrument.Meter.Name == serviceName && instrument.Name == "lab.orders.operations")
            {
                listener.EnableMeasurementEvents(instrument);
            }
        };
        metrics.SetMeasurementEventCallback<long>((_, measurement, _, _) => Interlocked.Add(ref count, measurement));
        metrics.Start();

        var response = await CreateOrders().AcceptAsync(
            new OrderRequest(caller, idempotencyKey, [new("LAB-PEN", 1)]), cancellationToken);
        var receipt = Assert.IsType<OrderReceipt>(response.Receipt);
        Assert.NotNull(completed);
        Assert.Equal("orders.accept", completed.OperationName);
        Assert.Equal(receipt.OrderId.ToString("D"), completed.GetTagItem("lab.order.id"));
        Assert.Equal("Accepted", completed.GetTagItem("lab.operation.outcome"));
        Assert.DoesNotContain(completed.TagObjects, tag => Equals(tag.Value, caller) || Equals(tag.Value, idempotencyKey));
        Assert.Equal(1L, Interlocked.Read(ref count));
    }

    [Fact]
    public async Task UnpayableOrdersNeverWriteAnIdempotencyKeyOrOutboxCommandAsync()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var suffix = Guid.NewGuid().ToString("N");
        var free = "FREE-" + suffix;
        var invalidCurrency = "CURRENCY-" + suffix;
        await using var catalog = postgres.Orders(migrate: true).CreateDbContext();
        await catalog.Database.ExecuteSqlInterpolatedAsync(
            $"""INSERT INTO offers ("Sku", "UnitPriceMinor", "Currency") VALUES ({free}, 0, 'USD'), ({invalidCurrency}, 100, 'usd')""",
            cancellationToken);
        var messageCount = await catalog.Outbox.CountAsync(cancellationToken);
        var caller = "nonpayable-" + suffix;
        var request = new OrderRequest(caller, "checkout", [new(free, 1)]);

        Assert.Equal(OrderOutcome.NonPayableTotal, (await CreateOrders().AcceptAsync(request, cancellationToken)).Outcome);
        Assert.Equal(OrderOutcome.InvalidOfferCurrency,
            (await CreateOrders().AcceptAsync(request with { Items = [new(invalidCurrency, 1)] }, cancellationToken)).Outcome);
        Assert.Equal(messageCount, await catalog.Outbox.CountAsync(cancellationToken));
        Assert.False(await catalog.Idempotency.AnyAsync(entry => entry.CallerId == caller, cancellationToken));
    }

    [Fact]
    public async Task OutboxInsertFailureRollsBackTheOrderAndItsIdempotencyKeyAsync()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var caller = "failure-" + Guid.NewGuid().ToString("N");
        var request = new OrderRequest(caller, "atomic", [new("LAB-PEN", 3)]);
        await using var migrator = postgres.Orders(migrate: true).CreateDbContext();
        var orderCount = await migrator.Orders.CountAsync(cancellationToken);
        var messageCount = await migrator.Outbox.CountAsync(cancellationToken);
        await migrator.Database.ExecuteSqlRawAsync(
            "ALTER TABLE outbox ADD CONSTRAINT ck_test_force_outbox_failure CHECK (false) NOT VALID", cancellationToken);
        try
        {
            var rejected = await Assert.ThrowsAsync<DbUpdateException>(
                () => CreateOrders().AcceptAsync(request, cancellationToken));
            var postgresError = Assert.IsType<PostgresException>(rejected.InnerException);
            Assert.Equal("ck_test_force_outbox_failure", postgresError.ConstraintName);
            Assert.Equal(orderCount, await migrator.Orders.CountAsync(cancellationToken));
            Assert.Equal(messageCount, await migrator.Outbox.CountAsync(cancellationToken));
            Assert.False(await migrator.Idempotency.AnyAsync(entry => entry.CallerId == caller, cancellationToken));
        }
        finally
        {
            using var cleanup = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            await migrator.Database.ExecuteSqlRawAsync(
                "ALTER TABLE outbox DROP CONSTRAINT ck_test_force_outbox_failure", cleanup.Token);
        }

        Assert.Equal(OrderOutcome.Accepted, (await CreateOrders().AcceptAsync(request, cancellationToken)).Outcome);
    }

    [Fact]
    public async Task ConcurrentReservationsCannotOversellAndAllocationCanBeCompensatedAsync()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var sku = "STOCK-" + Guid.NewGuid().ToString("N");
        await using (var database = postgres.Inventory(migrate: true).CreateDbContext())
        {
            database.Stock.Add(new StockItem(sku, 10));
            await database.SaveChangesAsync(cancellationToken);
        }

        var inventory = CreateInventory();
        var first = new ReserveStockRequest(Guid.NewGuid(), [new(sku, 8)]);
        var second = first with { OperationId = Guid.NewGuid() };
        var results = await Task.WhenAll(
            inventory.ReserveAsync(first, cancellationToken), inventory.ReserveAsync(second, cancellationToken));
        var winner = Assert.Single(results, item => item.Outcome == ReservationOutcome.Reserved).OperationId;
        Assert.Single(results, item => item.Outcome == ReservationOutcome.InsufficientStock);
        Assert.Equal(ReservationOutcome.Allocated, (await inventory.AllocateAsync(winner, cancellationToken)).Outcome);
        Assert.Equal(ReservationOutcome.Allocated, (await CreateInventory().AllocateAsync(winner, cancellationToken)).Outcome);
        await using var observation = postgres.Inventory().CreateDbContext();
        var allocated = await observation.Stock.AsNoTracking().SingleAsync(item => item.Sku == sku, cancellationToken);
        Assert.Equal(2, allocated.Available);
        Assert.Equal(8, allocated.Allocated);
        Assert.Equal(0, allocated.Reserved);
        Assert.Equal(ReservationOutcome.Released, (await CreateInventory().ReleaseAsync(winner, cancellationToken)).Outcome);
        Assert.Equal(ReservationOutcome.Released, (await CreateInventory().ReleaseAsync(winner, cancellationToken)).Outcome);
        var late = new ReserveStockRequest(winner, [new(sku, 8)]);
        Assert.Equal(ReservationOutcome.Released, (await CreateInventory().ReserveAsync(late, cancellationToken)).Outcome);
        var restored = await observation.Stock.AsNoTracking().SingleAsync(item => item.Sku == sku, cancellationToken);
        Assert.Equal(10, restored.Available);
        Assert.Equal(0, restored.Allocated);
    }

    [Fact]
    public async Task ConcurrentClosurePreventsOrCompensatesAReservationAsync()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var sku = "CLOSE-" + Guid.NewGuid().ToString("N");
        await using (var setup = postgres.Inventory(migrate: true).CreateDbContext())
        {
            setup.Stock.Add(new StockItem(sku, 5));
            await setup.SaveChangesAsync(cancellationToken);
        }
        var request = new ReserveStockRequest(Guid.NewGuid(), [new(sku, 5)]);

        await Task.WhenAll(CreateInventory().ReserveAsync(request, cancellationToken),
            CreateInventory().ReleaseAsync(request.OperationId, cancellationToken));
        Assert.Equal(ReservationOutcome.Released,
            (await CreateInventory().ReserveAsync(request, cancellationToken)).Outcome);
        await using var database = postgres.Inventory().CreateDbContext();
        Assert.Equal(5, (await database.Stock.AsNoTracking().SingleAsync(item => item.Sku == sku, cancellationToken)).Available);

        var unseen = request with { OperationId = Guid.NewGuid() };
        Assert.Equal(ReservationOutcome.Released,
            (await CreateInventory().ReleaseAsync(unseen.OperationId, cancellationToken)).Outcome);
        Assert.Equal(ReservationOutcome.Released, (await CreateInventory().ReserveAsync(unseen, cancellationToken)).Outcome);
    }

    [Fact]
    public async Task PaymentAuthorizationDeclineAndReversalAreDurableAndIdempotentAsync()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var request = new AuthorizePaymentRequest(Guid.NewGuid(), 1234, "USD", PaymentSimulation.Approve);
        var attempts = Enumerable.Range(0, 8).Select(_ => CreatePayments().AuthorizeAsync(request, cancellationToken));
        var approved = await Task.WhenAll(attempts);
        Assert.All(approved, response => Assert.Equal(PaymentOutcome.Authorized, response.Outcome));
        Assert.Equal(PaymentOutcome.Conflict,
            (await CreatePayments().AuthorizeAsync(request with { AmountMinor = 1235 }, cancellationToken)).Outcome);

        var decline = request with { OperationId = Guid.NewGuid(), Simulation = PaymentSimulation.Decline };
        Assert.Equal(PaymentOutcome.Declined, (await CreatePayments().AuthorizeAsync(decline, cancellationToken)).Outcome);
        Assert.Equal(PaymentOutcome.Declined, (await CreatePayments().AuthorizeAsync(decline, cancellationToken)).Outcome);

        var closures = await Task.WhenAll(CreatePayments().ReverseAsync(request.OperationId, cancellationToken),
            CreatePayments().ReverseAsync(request.OperationId, cancellationToken));
        Assert.All(closures, closure => Assert.Equal(PaymentOutcome.Reversed, closure.Outcome));
        Assert.Equal(PaymentOutcome.Reversed, (await CreatePayments().AuthorizeAsync(request, cancellationToken)).Outcome);

        var unseen = request with { OperationId = Guid.NewGuid() };
        await Task.WhenAll(CreatePayments().ReverseAsync(unseen.OperationId, cancellationToken),
            CreatePayments().AuthorizeAsync(unseen, cancellationToken));
        Assert.Equal(PaymentOutcome.Reversed, (await CreatePayments().AuthorizeAsync(unseen, cancellationToken)).Outcome);
        var closureBeforeAuthorization = request with { OperationId = Guid.NewGuid() };
        Assert.Equal(PaymentOutcome.Reversed,
            (await CreatePayments().ReverseAsync(closureBeforeAuthorization.OperationId, cancellationToken)).Outcome);
        Assert.Equal(PaymentOutcome.Reversed,
            (await CreatePayments().AuthorizeAsync(closureBeforeAuthorization, cancellationToken)).Outcome);

        await using var database = postgres.Payments().CreateDbContext();
        var persisted = await database.Operations.SingleAsync(item => item.OperationId == request.OperationId, cancellationToken);
        Assert.Equal(PaymentState.Reversed, persisted.State);
        Assert.NotNull(persisted.ReversedAt);
        var tombstone = await database.Operations.SingleAsync(
            item => item.OperationId == closureBeforeAuthorization.OperationId, cancellationToken);
        Assert.Null(tombstone.AmountMinor);
    }

    private OrderPlacement CreateOrders()
    {
        return new OrderPlacement(postgres.Orders(), TimeProvider.System, NullLogger<OrderPlacement>.Instance);
    }

    private static async Task AssertDeniedAsync(
        NpgsqlConnection runtime, string statement, CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(statement, runtime);
        var denied = await Assert.ThrowsAsync<PostgresException>(() => command.ExecuteNonQueryAsync(cancellationToken));
        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, denied.SqlState);
    }

    private InventoryOperations CreateInventory()
    {
        return new InventoryOperations(postgres.Inventory(), NullLogger<InventoryOperations>.Instance);
    }

    private PaymentOperations CreatePayments()
    {
        return new PaymentOperations(postgres.Payments(), TimeProvider.System, NullLogger<PaymentOperations>.Instance);
    }
}
