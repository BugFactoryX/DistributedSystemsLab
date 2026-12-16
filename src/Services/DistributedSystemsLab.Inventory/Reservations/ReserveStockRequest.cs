namespace DistributedSystemsLab.Inventory.Reservations;

public sealed record ReserveStockRequest(Guid OperationId, IReadOnlyList<StockQuantity> Items);
