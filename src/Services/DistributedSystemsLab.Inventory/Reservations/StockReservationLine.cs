namespace DistributedSystemsLab.Inventory.Reservations;

public sealed class StockReservationLine
{
    private StockReservationLine()
    {
    }

    internal StockReservationLine(Guid operationId, StockQuantity quantity)
    {
        OperationId = operationId;
        Sku = quantity.Sku;
        Quantity = quantity.Quantity;
    }

    public Guid OperationId { get; private set; }
    public string Sku { get; private set; } = string.Empty;
    public int Quantity { get; private set; }
}
