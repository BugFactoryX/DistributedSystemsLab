namespace DistributedSystemsLab.Inventory.Reservations;

public sealed partial class InventoryOperations(
    IDbContextFactory<InventoryDbContext> contextFactory, ILogger<InventoryOperations> logger)
{
    private const int MaximumItems = 100;
    private const int MaximumQuantity = 10_000;

    public async Task<ReservationResult> ReserveAsync(ReserveStockRequest request, CancellationToken cancellationToken)
    {
        using var activity = ServiceTelemetry.Source.StartActivity("inventory.reserve");
        cancellationToken.ThrowIfCancellationRequested();
        if (!TryNormalize(request, out var items))
        {
            return Result(activity, request.OperationId, ReservationOutcome.InvalidRequest);
        }

        await using var database = await contextFactory.CreateDbContextAsync(cancellationToken);
        await using var transaction = await database.Database.BeginTransactionAsync(
            IsolationLevel.ReadCommitted, cancellationToken);
        var outcome = await ReserveInTransactionAsync(database, request.OperationId, items, orderId: null, cancellationToken);
        await database.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return Result(activity, request.OperationId, outcome);
    }

    internal static async Task<ReservationOutcome> ReserveFromMessageAsync(
        InventoryDbContext database, Guid orderId, ReserveStockRequest request, CancellationToken cancellationToken)
    {
        return TryNormalize(request, out var items)
            ? await ReserveInTransactionAsync(database, request.OperationId, items, orderId, cancellationToken)
            : ReservationOutcome.InvalidRequest;
    }

    private static async Task<ReservationOutcome> ReserveInTransactionAsync(
        InventoryDbContext database, Guid operationId, List<StockQuantity> items, Guid? orderId, CancellationToken cancellationToken)
    {
        var existing = await LockReservationAsync(database, operationId, cancellationToken);
        if (existing is not null)
        {
            if (orderId.HasValue && existing.OrderId != orderId)
            {
                return ReservationOutcome.Conflict;
            }

            var matches = existing.Lines.Count == 0 || existing.Lines
                .OrderBy(line => line.Sku, StringComparer.Ordinal)
                .Select(line => new StockQuantity(line.Sku, line.Quantity)).SequenceEqual(items);
            return matches ? GetOutcome(existing.State) : ReservationOutcome.Conflict;
        }

        var skus = items.Select(item => item.Sku).ToArray();
        var stock = await LockStockAsync(database, skus, cancellationToken);
        var available = stock.Count == items.Count &&
            items.All(item => stock.Single(row => row.Sku == item.Sku).CanReserve(item.Quantity));
        if (available)
        {
            foreach (var item in items)
            {
                stock.Single(row => row.Sku == item.Sku).Reserve(item.Quantity);
            }
        }

        var state = available ? ReservationState.Reserved : ReservationState.Rejected;
        var lines = items.Select(item => new StockReservationLine(operationId, item)).ToList();
        database.Reservations.Add(new StockReservation(operationId, state, lines, orderId));
        return GetOutcome(state);
    }

    public Task<ReservationResult> ReleaseAsync(Guid operationId, CancellationToken cancellationToken)
    {
        return ChangeAsync(operationId, release: true, cancellationToken);
    }

    public Task<ReservationResult> AllocateAsync(Guid operationId, CancellationToken cancellationToken)
    {
        return ChangeAsync(operationId, release: false, cancellationToken);
    }

    private async Task<ReservationResult> ChangeAsync(Guid operationId, bool release, CancellationToken cancellationToken)
    {
        using var activity = ServiceTelemetry.Source.StartActivity(release ? "inventory.release" : "inventory.allocate");
        cancellationToken.ThrowIfCancellationRequested();
        if (operationId == Guid.Empty)
        {
            return Result(activity, operationId, ReservationOutcome.InvalidRequest);
        }

        await using var database = await contextFactory.CreateDbContextAsync(cancellationToken);
        await using var transaction = await database.Database.BeginTransactionAsync(
            IsolationLevel.ReadCommitted, cancellationToken);
        var outcome = await ChangeInTransactionAsync(database, operationId, orderId: null, release, cancellationToken);
        await database.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return Result(activity, operationId, outcome);
    }

    internal static async Task<ReservationOutcome> ChangeInTransactionAsync(
        InventoryDbContext database, Guid operationId, Guid? orderId, bool release, CancellationToken cancellationToken)
    {
        var reservation = await LockReservationAsync(database, operationId, cancellationToken);
        if (reservation is null)
        {
            if (!release)
            {
                return ReservationOutcome.NotReserved;
            }

            // Close an unseen operation before a late reserve can have a stock effect.
            database.Reservations.Add(new StockReservation(operationId, ReservationState.Released, [], orderId));
            return ReservationOutcome.Released;
        }

        if (orderId.HasValue && reservation.OrderId != orderId)
        {
            return ReservationOutcome.Conflict;
        }

        var state = reservation.State;
        if (state == ReservationState.Released || (!release && state != ReservationState.Reserved))
        {
            return GetOutcome(state);
        }

        if (state is ReservationState.Reserved or ReservationState.Allocated)
        {
            var skus = reservation.Lines.Select(line => line.Sku).ToArray();
            var stock = await LockStockAsync(database, skus, cancellationToken);
            foreach (var line in reservation.Lines)
            {
                var item = stock.Single(row => row.Sku == line.Sku);
                if (release)
                {
                    item.Release(line.Quantity, state == ReservationState.Allocated);
                }
                else
                {
                    item.Allocate(line.Quantity);
                }
            }
        }

        if (release)
        {
            reservation.MarkReleased();
        }
        else
        {
            reservation.MarkAllocated();
        }

        return GetOutcome(reservation.State);
    }

    private ReservationResult Result(Activity? activity, Guid operationId, ReservationOutcome outcome)
    {
        activity?.SetTag("lab.operation.id", operationId.ToString("D"));
        ServiceTelemetry.Record(activity, outcome.ToString());
        LogOutcome(logger, operationId, outcome);
        return new ReservationResult(operationId, outcome);
    }

    private static async Task<StockReservation?> LockReservationAsync(
        InventoryDbContext database, Guid operationId, CancellationToken cancellationToken)
    {
        // The transaction-level lock also serializes attempts for an operation with no row yet.
        await database.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT pg_advisory_xact_lock(hashtextextended({operationId.ToString("N")}, 0))", cancellationToken);
        return await database.Reservations.Include(reservation => reservation.Lines)
            .SingleOrDefaultAsync(reservation => reservation.OperationId == operationId, cancellationToken);
    }

    private static Task<List<StockItem>> LockStockAsync(
        InventoryDbContext database, string[] skus, CancellationToken cancellationToken)
    {
        // Every operation locks SKU rows in the same database order.
        return database.Stock.FromSqlInterpolated(
            $"""SELECT * FROM stock WHERE "Sku" = ANY({skus}) ORDER BY "Sku" FOR UPDATE""")
            .ToListAsync(cancellationToken);
    }

    private static ReservationOutcome GetOutcome(ReservationState state)
    {
        return state switch
        {
            ReservationState.Reserved => ReservationOutcome.Reserved,
            ReservationState.Allocated => ReservationOutcome.Allocated,
            ReservationState.Released => ReservationOutcome.Released,
            ReservationState.Rejected => ReservationOutcome.InsufficientStock,
            _ => throw new ArgumentOutOfRangeException(nameof(state), state, "Unknown reservation state.")
        };
    }

    private static bool TryNormalize(ReserveStockRequest request, out List<StockQuantity> items)
    {
        items = [];
        if (request.OperationId == Guid.Empty || request.Items is null || request.Items.Count is < 1 or > MaximumItems)
        {
            return false;
        }

        foreach (var item in request.Items)
        {
            if (item is null || string.IsNullOrEmpty(item.Sku) || item.Sku.Length > StockItem.MaximumSkuLength ||
                item.Sku.Any(value => !char.IsAsciiLetterOrDigit(value) && value is not ('-' or '_' or '.')) ||
                item.Quantity is < 1 or > MaximumQuantity ||
                items.Any(existing => StringComparer.Ordinal.Equals(existing.Sku, item.Sku)))
            {
                return false;
            }

            items.Add(item);
        }

        items.Sort((left, right) => StringComparer.Ordinal.Compare(left.Sku, right.Sku));
        return true;
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Inventory operation {OperationId} returned {Outcome}")]
    private static partial void LogOutcome(ILogger logger, Guid operationId, ReservationOutcome outcome);
}
