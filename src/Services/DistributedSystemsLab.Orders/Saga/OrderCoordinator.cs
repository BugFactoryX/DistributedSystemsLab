namespace DistributedSystemsLab.Orders.Saga;

internal enum CancellationOutcome
{
    Accepted,
    Missing,
    AlreadyConfirmed
}

internal sealed class OrderCoordinator(IDbContextFactory<OrdersDbContext> contextFactory, TimeProvider clock)
{
    private const int ReconciliationBatchSize = 16;

    public async Task<CancellationOutcome> CancelAsync(Guid orderId, string caller, CancellationToken cancellationToken)
    {
        await using var database = await contextFactory.CreateDbContextAsync(cancellationToken);
        if (!await database.Idempotency.AnyAsync(entry => entry.OrderId == orderId && entry.CallerId == caller &&
                entry.Operation == OrderOperation.PlaceOrder, cancellationToken))
        {
            return CancellationOutcome.Missing;
        }

        await using var transaction = await database.Database.BeginTransactionAsync(
            IsolationLevel.ReadCommitted, cancellationToken);
        var saga = await LockAsync(database, orderId, cancellationToken);
        var order = await database.Orders.SingleAsync(record => record.Id == orderId, cancellationToken);
        if (order.State == OrderState.Confirmed)
        {
            return CancellationOutcome.AlreadyConfirmed;
        }

        if (order.State == OrderState.Pending)
        {
            var active = saga ?? throw new InvalidOperationException("The pending order requires its durable saga.");
            var now = clock.GetUtcNow();
            Record(database, active, SagaEvent.CancellationRequested, now);
            BeginClosure(database, active, order, now, cause: null);
            await database.SaveChangesAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
        return CancellationOutcome.Accepted;
    }

    public async Task ApplyResultAsync(OrdersDbContext database, string type, OperationResultMessage result,
        AuthorizePaymentMessage? paymentTerms, Guid cause, CancellationToken cancellationToken)
    {
        var saga = await LockAsync(database, result.OrderId, cancellationToken);
        if (saga is null || saga.Phase == SagaPhase.Completed)
        {
            return;
        }

        if ((type is MessageRoutes.PaymentAuthorized or MessageRoutes.PaymentDeclined or MessageRoutes.PaymentClosed) &&
            saga.PaymentOperationId != result.OperationId)
        {
            return;
        }

        var order = await database.Orders.SingleAsync(record => record.Id == saga.OrderId, cancellationToken);
        var now = clock.GetUtcNow();
        if (saga.Phase == SagaPhase.Authorizing && paymentTerms is not null &&
            (paymentTerms.AmountMinor != order.TotalMinor || !StringComparer.Ordinal.Equals(paymentTerms.Currency, order.Currency)))
        {
            Record(database, saga, SagaEvent.PaymentTermsMismatch, now);
            BeginClosure(database, saga, order, now, cause);
            return;
        }

        switch (saga.Phase, type)
        {
            case (SagaPhase.Reserving, MessageRoutes.StockReserved):
                Record(database, saga, SagaEvent.StockReserved, now);
                var operation = saga.AssignPayment();
                var authorization = new AuthorizePaymentMessage(order.Id, operation, order.TotalMinor, order.Currency);
                var authorize = Enqueue(database, MessageRoutes.AuthorizePayment, authorization, now, cause);
                saga.AwaitForward(SagaPhase.Authorizing, authorize, now);
                break;
            case (SagaPhase.Authorizing, MessageRoutes.PaymentAuthorized):
                Record(database, saga, SagaEvent.PaymentAuthorized, now);
                var commit = Enqueue(database, MessageRoutes.CommitStock, new OperationReferenceMessage(order.Id, order.Id), now, cause);
                saga.AwaitForward(SagaPhase.Committing, commit, now);
                break;
            case (SagaPhase.Committing, MessageRoutes.StockCommitted):
                Record(database, saga, SagaEvent.StockCommitted, now);
                Finish(database, saga, order, OrderState.Confirmed, SagaEvent.OrderConfirmed, now);
                break;
            case (SagaPhase.Reserving, MessageRoutes.StockRejected):
                Record(database, saga, SagaEvent.StockRejected, now);
                BeginClosure(database, saga, order, now, cause);
                break;
            case (SagaPhase.Authorizing, MessageRoutes.PaymentDeclined):
                Record(database, saga, SagaEvent.PaymentDeclined, now);
                BeginClosure(database, saga, order, now, cause);
                break;
            case (SagaPhase.Committing, MessageRoutes.StockCommitRejected):
                Record(database, saga, SagaEvent.StockCommitRejected, now);
                BeginClosure(database, saga, order, now, cause);
                break;
            case (SagaPhase.Closing, MessageRoutes.StockClosed) when !saga.StockClosed:
                saga.ConfirmStockClosure();
                Record(database, saga, SagaEvent.StockClosed, now);
                FinishIfClosed(database, saga, order, now);
                break;
            case (SagaPhase.Closing, MessageRoutes.PaymentClosed) when saga.AwaitingPaymentClosure:
                saga.ConfirmPaymentClosure();
                Record(database, saga, SagaEvent.PaymentClosed, now);
                FinishIfClosed(database, saga, order, now);
                break;
        }
    }

    public async Task ReconcileDueAsync(CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        await using var read = await contextFactory.CreateDbContextAsync(cancellationToken);
        var due = await read.Sagas.AsNoTracking().Where(saga => saga.NextActionAt <= now)
            .OrderBy(saga => saga.NextActionAt).ThenBy(saga => saga.OrderId).Select(saga => saga.OrderId)
            .Take(ReconciliationBatchSize).ToArrayAsync(cancellationToken);
        foreach (var orderId in due)
        {
            await ReconcileAsync(orderId, cancellationToken);
        }
    }

    private async Task ReconcileAsync(Guid orderId, CancellationToken cancellationToken)
    {
        await using var database = await contextFactory.CreateDbContextAsync(cancellationToken);
        await using var transaction = await database.Database.BeginTransactionAsync(
            IsolationLevel.ReadCommitted, cancellationToken);
        var acquired = await database.Database.SqlQuery<bool>($"""
            SELECT pg_try_advisory_xact_lock(hashtextextended({LockScope(orderId)}, 0)) AS "Value"
            """).SingleAsync(cancellationToken);
        if (!acquired)
        {
            return;
        }

        var saga = await LoadAsync(database, orderId, cancellationToken);
        var now = clock.GetUtcNow();
        if (saga?.NextActionAt is not { } scheduled || scheduled > now)
        {
            return;
        }

        var parent = await FindReconciliationTraceAsync(database, saga, cancellationToken);
        using var activity = ServiceTelemetry.Source.StartActivity("orders.saga.reconcile", ActivityKind.Internal, parent);
        activity?.SetTag("lab.order.id", orderId.ToString("D"));
        var order = await database.Orders.Include(record => record.Lines)
            .SingleAsync(record => record.Id == orderId, cancellationToken);
        if (saga.Phase == SagaPhase.Closing)
        {
            await ReconcileClosureAsync(database, saga, order, now, cancellationToken);
        }
        else if (saga.Phase == SagaPhase.LegacyClosure)
        {
            Record(database, saga, SagaEvent.PaymentTermsMismatch, now);
            BeginClosure(database, saga, order, now, saga.ForwardCommandId);
        }
        else if (saga.Attempts >= OrderSaga.ResponseAttempts)
        {
            Record(database, saga, SagaEvent.ForwardResultUnverified, now);
            BeginClosure(database, saga, order, now, saga.ForwardCommandId);
        }
        else
        {
            await ReconcileForwardAsync(database, saga, order, now, cancellationToken);
        }

        await database.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        ServiceTelemetry.Record(activity, order.State.ToString());
    }

    private static async Task ReconcileForwardAsync(OrdersDbContext database, OrderSaga saga, Order order,
        DateTimeOffset now, CancellationToken cancellationToken)
    {
        var previous = saga.ForwardCommandId;
        var next = previous;
        if (await CanReissueAsync(database, previous, cancellationToken))
        {
            var (type, data) = ForwardCommand(saga, order);
            next = Enqueue(database, type, data, now, previous);
        }

        saga.RetryForward(next, now);
    }

    private static async Task<ActivityContext> FindReconciliationTraceAsync(OrdersDbContext database, OrderSaga saga,
        CancellationToken cancellationToken)
    {
        Guid? previous = saga.ForwardCommandId;
        if (saga.Phase == SagaPhase.Closing)
        {
            previous = saga.StockClosed ? saga.PaymentCloseCommandId : saga.StockCloseCommandId;
        }

        var trace = await database.Outbox.AsNoTracking().Where(command => command.Id == previous)
            .Select(command => new { command.TraceParent, command.TraceState }).SingleOrDefaultAsync(cancellationToken);
        // The persisted parent crosses the worker boundary. A dropped remote parent still propagates its context.
        return ActivityContext.TryParse(trace?.TraceParent, trace?.TraceState, isRemote: true, out var context)
            ? context
            : default;
    }

    private static (string Type, IOperationMessage Command) ForwardCommand(OrderSaga saga, Order order)
    {
        return saga.Phase switch
        {
            SagaPhase.Reserving => (MessageRoutes.ReserveStock,
                new ReserveStockMessage(order.Id, order.Id,
                    [.. order.Lines.OrderBy(line => line.Sku, StringComparer.Ordinal).Select(line => new StockItemMessage(line.Sku, line.Quantity))])),
            SagaPhase.Authorizing when saga.PaymentOperationId is { } operation => (MessageRoutes.AuthorizePayment,
                new AuthorizePaymentMessage(order.Id, operation, order.TotalMinor, order.Currency)),
            SagaPhase.Committing => (MessageRoutes.CommitStock, new OperationReferenceMessage(order.Id, order.Id)),
            _ => throw new InvalidOperationException("The saga has no forward command to reconcile.")
        };
    }

    private static async Task ReconcileClosureAsync(OrdersDbContext database, OrderSaga saga, Order order,
        DateTimeOffset now, CancellationToken cancellationToken)
    {
        if (saga.Attempts >= OrderSaga.ResponseAttempts && order.State != OrderState.NeedsAttention)
        {
            order.UpdateState(OrderState.NeedsAttention);
            Record(database, saga, SagaEvent.NeedsAttention, now);
        }

        var stockClose = saga.StockCloseCommandId;
        if (!saga.StockClosed && await CanReissueAsync(database, stockClose, cancellationToken))
        {
            stockClose = Enqueue(database, MessageRoutes.CloseStock, new OperationReferenceMessage(order.Id, order.Id),
                now, stockClose);
        }

        var paymentClose = saga.PaymentCloseCommandId;
        if (saga.AwaitingPaymentClosure && saga.PaymentOperationId is { } operation &&
            await CanReissueAsync(database, paymentClose, cancellationToken))
        {
            paymentClose = Enqueue(database, MessageRoutes.ClosePayment, new OperationReferenceMessage(order.Id, operation),
                now, paymentClose);
        }

        saga.RetryClosure(stockClose, paymentClose, now);
    }

    private static async Task<bool> CanReissueAsync(OrdersDbContext database, Guid? previous, CancellationToken cancellationToken)
    {
        // The relay owns transport retries while a previous command is still deliverable.
        return !await database.Outbox.AnyAsync(command => command.Id == previous &&
            command.PublishedAt == null && command.FailedAt == null, cancellationToken);
    }

    private static void BeginClosure(OrdersDbContext database, OrderSaga saga, Order order, DateTimeOffset now, Guid? cause)
    {
        var stockClose = Enqueue(database, MessageRoutes.CloseStock, new OperationReferenceMessage(order.Id, order.Id), now, cause);
        Guid? paymentClose = saga.PaymentOperationId is { } operation
            ? Enqueue(database, MessageRoutes.ClosePayment, new OperationReferenceMessage(order.Id, operation), now, cause)
            : null;
        saga.AwaitClosure(stockClose, paymentClose, now);
        order.UpdateState(OrderState.Cancelling);
    }

    private static void FinishIfClosed(OrdersDbContext database, OrderSaga saga, Order order, DateTimeOffset now)
    {
        if (saga.StockClosed && !saga.AwaitingPaymentClosure)
        {
            Finish(database, saga, order, OrderState.Cancelled, SagaEvent.OrderCancelled, now);
        }
    }

    private static void Finish(OrdersDbContext database, OrderSaga saga, Order order, OrderState state,
        SagaEvent history, DateTimeOffset now)
    {
        saga.Complete();
        order.UpdateState(state);
        Record(database, saga, history, now);
    }

    private static Guid Enqueue(OrdersDbContext database, string type, IOperationMessage body, DateTimeOffset time, Guid? cause)
    {
        var command = new OutboxMessage(type, body, time, cause);
        database.Outbox.Add(command);
        return command.Id;
    }

    private static void Record(OrdersDbContext database, OrderSaga saga, SagaEvent history, DateTimeOffset now)
    {
        database.SagaEvents.Add(new SagaHistory(saga, history, now));
    }

    private static async Task<OrderSaga?> LockAsync(OrdersDbContext database, Guid orderId, CancellationToken cancellationToken)
    {
        // Cancellation, timer handling and message results all lock the same order before reading its saga.
        await database.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT pg_advisory_xact_lock(hashtextextended({LockScope(orderId)}, 0))", cancellationToken);
        return await LoadAsync(database, orderId, cancellationToken);
    }

    private static Task<OrderSaga?> LoadAsync(OrdersDbContext database, Guid orderId, CancellationToken cancellationToken) =>
        database.Sagas.SingleOrDefaultAsync(saga => saga.OrderId == orderId, cancellationToken);

    private static string LockScope(Guid orderId) => $"saga:{orderId:N}";
}
