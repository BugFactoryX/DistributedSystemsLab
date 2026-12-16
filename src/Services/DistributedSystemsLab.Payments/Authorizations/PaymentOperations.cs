namespace DistributedSystemsLab.Payments.Authorizations;

public sealed partial class PaymentOperations(
    IDbContextFactory<PaymentsDbContext> contextFactory, TimeProvider clock, ILogger<PaymentOperations> logger)
{
    public async Task<PaymentResult> AuthorizeAsync(AuthorizePaymentRequest request, CancellationToken cancellationToken)
    {
        using var activity = ServiceTelemetry.Source.StartActivity("payments.authorize");
        cancellationToken.ThrowIfCancellationRequested();
        if (!request.IsValid())
        {
            return Result(activity, request.OperationId, PaymentOutcome.InvalidRequest);
        }

        await using var database = await contextFactory.CreateDbContextAsync(cancellationToken);
        await using var transaction = await database.Database.BeginTransactionAsync(
            IsolationLevel.ReadCommitted, cancellationToken);
        var outcome = await AuthorizeInTransactionAsync(database, request, orderId: null, cancellationToken);
        await database.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return Result(activity, request.OperationId, outcome);
    }

    internal async Task<PaymentOutcome> AuthorizeFromMessageAsync(
        PaymentsDbContext database, Guid orderId, AuthorizePaymentRequest request, CancellationToken cancellationToken)
    {
        return request.IsValid()
            ? await AuthorizeInTransactionAsync(database, request, orderId, cancellationToken)
            : PaymentOutcome.InvalidRequest;
    }

    private async Task<PaymentOutcome> AuthorizeInTransactionAsync(
        PaymentsDbContext database, AuthorizePaymentRequest request, Guid? orderId, CancellationToken cancellationToken)
    {
        var existing = await LockOperationAsync(database, request.OperationId, cancellationToken);
        if (existing is not null)
        {
            var matches = (!orderId.HasValue || existing.OrderId == orderId) && existing.Matches(request);
            return matches ? GetOutcome(existing.State) : PaymentOutcome.Conflict;
        }

        var operation = new PaymentOperation(request, clock.GetUtcNow(), orderId);
        database.Operations.Add(operation);
        return GetOutcome(operation.State);
    }

    public async Task<PaymentResult> ReverseAsync(Guid operationId, CancellationToken cancellationToken)
    {
        using var activity = ServiceTelemetry.Source.StartActivity("payments.reverse");
        cancellationToken.ThrowIfCancellationRequested();
        if (operationId == Guid.Empty)
        {
            return Result(activity, operationId, PaymentOutcome.InvalidRequest);
        }

        await using var database = await contextFactory.CreateDbContextAsync(cancellationToken);
        await using var transaction = await database.Database.BeginTransactionAsync(
            IsolationLevel.ReadCommitted, cancellationToken);
        var outcome = await ReverseInTransactionAsync(database, operationId, orderId: null, cancellationToken);
        await database.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return Result(activity, operationId, outcome);
    }

    internal async Task<PaymentOutcome> ReverseInTransactionAsync(
        PaymentsDbContext database, Guid operationId, Guid? orderId, CancellationToken cancellationToken)
    {
        var operation = await LockOperationAsync(database, operationId, cancellationToken);
        if (operation is null)
        {
            // Retain a closed operation even if authorization has not reached the owner.
            database.Operations.Add(new PaymentOperation(operationId, clock.GetUtcNow(), orderId));
        }
        else if (orderId.HasValue && operation.OrderId != orderId)
        {
            return PaymentOutcome.Conflict;
        }
        else if (operation.State != PaymentState.Reversed)
        {
            operation.Reverse(clock.GetUtcNow());
        }
        return PaymentOutcome.Reversed;
    }

    private PaymentResult Result(Activity? activity, Guid operationId, PaymentOutcome outcome)
    {
        activity?.SetTag("lab.operation.id", operationId.ToString("D"));
        ServiceTelemetry.Record(activity, outcome.ToString());
        LogOutcome(logger, operationId, outcome);
        return new PaymentResult(operationId, outcome);
    }

    private static async Task<PaymentOperation?> LockOperationAsync(
        PaymentsDbContext database, Guid operationId, CancellationToken cancellationToken)
    {
        await database.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT pg_advisory_xact_lock(hashtextextended({operationId.ToString("N")}, 0))", cancellationToken);
        return await database.Operations.SingleOrDefaultAsync(
            operation => operation.OperationId == operationId, cancellationToken);
    }

    private static PaymentOutcome GetOutcome(PaymentState state)
    {
        return state switch
        {
            PaymentState.Authorized => PaymentOutcome.Authorized,
            PaymentState.Declined => PaymentOutcome.Declined,
            PaymentState.Reversed => PaymentOutcome.Reversed,
            _ => throw new ArgumentOutOfRangeException(nameof(state), state, "Unknown payment state.")
        };
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Payment operation {OperationId} returned {Outcome}")]
    private static partial void LogOutcome(ILogger logger, Guid operationId, PaymentOutcome outcome);
}
