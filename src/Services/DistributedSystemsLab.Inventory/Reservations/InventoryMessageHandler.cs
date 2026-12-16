namespace DistributedSystemsLab.Inventory.Reservations;

internal sealed class InventoryMessageHandler(TimeProvider clock) : IMessageHandler<InventoryDbContext>
{
    public async Task HandleAsync(InventoryDbContext database, MessageRoute route, MessageEnvelope message, CancellationToken cancellationToken)
    {
        var (command, kind, code) = route.Name switch
        {
            MessageRoutes.ReserveStock => await ReserveAsync(database, message, cancellationToken),
            MessageRoutes.CommitStock => await ChangeAsync(database, message, release: false, cancellationToken),
            MessageRoutes.CloseStock => await ChangeAsync(database, message, release: true, cancellationToken),
            _ => throw new InvalidMessageException("Inventory does not recognize this command.")
        };
        database.Add(new ServiceOutbox(kind, new OperationResultMessage(command.OrderId, command.OperationId, code),
            message, clock.GetUtcNow()));
    }

    private static async Task<(IOperationMessage Command, string Kind, string Code)> ReserveAsync(
        InventoryDbContext database, MessageEnvelope message, CancellationToken cancellationToken)
    {
        var command = message.Read<ReserveStockMessage>();
        if (command.OperationId != command.OrderId || command.Items is null || command.Items.Any(item => item is null))
        {
            throw new InvalidMessageException("An initial reservation requires its order identity and valid stock lines.");
        }

        var request = new ReserveStockRequest(command.OperationId,
            [.. command.Items.Select(item => new StockQuantity(item.Sku, item.Quantity))]);
        var outcome = await InventoryOperations.ReserveFromMessageAsync(database, command.OrderId, request, cancellationToken);
        var code = outcome switch
        {
            ReservationOutcome.Reserved => "reserved",
            ReservationOutcome.InsufficientStock => "insufficient-stock",
            ReservationOutcome.Released => "closed",
            ReservationOutcome.Allocated => "allocated",
            _ => throw new InvalidMessageException("The reservation command conflicts with the owned operation.")
        };
        var kind = outcome == ReservationOutcome.Reserved ? MessageRoutes.StockReserved : MessageRoutes.StockRejected;
        return (command, kind, code);
    }

    private static async Task<(IOperationMessage Command, string Kind, string Code)> ChangeAsync(
        InventoryDbContext database, MessageEnvelope message, bool release, CancellationToken cancellationToken)
    {
        var command = message.Read<OperationReferenceMessage>();
        if (command.OperationId != command.OrderId)
        {
            throw new InvalidMessageException("The reservation operation requires its order identity.");
        }

        var outcome = await InventoryOperations.ChangeInTransactionAsync(database, command.OperationId,
            command.OrderId, release, cancellationToken);
        return (release, outcome) switch
        {
            (true, ReservationOutcome.Released) => (command, MessageRoutes.StockClosed, "closed"),
            (false, ReservationOutcome.Allocated) => (command, MessageRoutes.StockCommitted, "committed"),
            (false, ReservationOutcome.NotReserved) => (command, MessageRoutes.StockCommitRejected, "not-reserved"),
            (false, ReservationOutcome.InsufficientStock) => (command, MessageRoutes.StockCommitRejected, "insufficient-stock"),
            (false, ReservationOutcome.Released) => (command, MessageRoutes.StockCommitRejected, "closed"),
            _ => throw new InvalidMessageException("The reservation command conflicts with the owned operation.")
        };
    }
}
