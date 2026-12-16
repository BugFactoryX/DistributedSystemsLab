namespace DistributedSystemsLab.Inventory.Reservations;

public sealed class StockReservation
{
    private StockReservation()
    {
    }

    internal StockReservation(Guid operationId, ReservationState state, List<StockReservationLine> lines, Guid? orderId = null)
    {
        OperationId = operationId;
        OrderId = orderId;
        State = state;
        Lines = lines;
    }

    public Guid OperationId { get; private set; }
    public Guid? OrderId { get; private set; }
    public ReservationState State { get; private set; }
    public List<StockReservationLine> Lines { get; private set; } = [];

    internal void MarkAllocated()
    {
        State = ReservationState.Allocated;
    }

    internal void MarkReleased()
    {
        State = ReservationState.Released;
    }
}
