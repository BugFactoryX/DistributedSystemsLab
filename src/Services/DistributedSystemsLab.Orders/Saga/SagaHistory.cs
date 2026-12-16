namespace DistributedSystemsLab.Orders.Saga;

internal enum SagaEvent
{
    StockReserved,
    StockRejected,
    PaymentAuthorized,
    PaymentDeclined,
    StockCommitted,
    StockCommitRejected,
    CancellationRequested,
    ForwardResultUnverified,
    PaymentTermsMismatch,
    StockClosed,
    PaymentClosed,
    NeedsAttention,
    OrderConfirmed,
    OrderCancelled
}

internal sealed class SagaHistory
{
    private SagaHistory()
    {
    }

    public SagaHistory(OrderSaga saga, SagaEvent kind, DateTimeOffset now)
    {
        OrderId = saga.OrderId;
        Version = saga.AdvanceVersion();
        Kind = kind;
        OccurredAt = now;
    }

    public Guid OrderId { get; private set; }
    public long Version { get; private set; }
    public SagaEvent Kind { get; private set; }
    public DateTimeOffset OccurredAt { get; private set; }
}
