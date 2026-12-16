namespace DistributedSystemsLab.Orders.Saga;

internal enum SagaPhase
{
    Reserving,
    Authorizing,
    Committing,
    LegacyClosure,
    Closing,
    Completed
}

internal sealed class OrderSaga
{
    public static TimeSpan ForwardWait { get; } = TimeSpan.FromSeconds(45);
    public const int ResponseAttempts = 3;
    private static readonly TimeSpan _closureInitialWait = TimeSpan.FromSeconds(8);
    private static readonly TimeSpan _reconciliationWait = TimeSpan.FromMinutes(1);

    private OrderSaga()
    {
    }

    public OrderSaga(Guid orderId, Guid commandId, DateTimeOffset now)
    {
        OrderId = orderId;
        AwaitForward(SagaPhase.Reserving, commandId, now);
    }

    public Guid OrderId { get; private set; }
    public SagaPhase Phase { get; private set; }
    public long Version { get; private set; }
    public int Attempts { get; private set; }
    public DateTimeOffset? NextActionAt { get; private set; }
    public Guid ForwardCommandId { get; private set; }
    public Guid? PaymentOperationId { get; private set; }
    public Guid? StockCloseCommandId { get; private set; }
    public Guid? PaymentCloseCommandId { get; private set; }
    public bool StockClosed { get; private set; }
    public bool PaymentClosed { get; private set; }
    public bool AwaitingPaymentClosure => PaymentOperationId.HasValue && !PaymentClosed;

    public Guid AssignPayment()
    {
        PaymentOperationId ??= Guid.NewGuid();
        return PaymentOperationId.Value;
    }

    public void AwaitForward(SagaPhase phase, Guid commandId, DateTimeOffset now)
    {
        Phase = phase;
        ForwardCommandId = commandId;
        Attempts = 1;
        NextActionAt = now + ForwardWait;
    }

    public void RetryForward(Guid commandId, DateTimeOffset now)
    {
        ForwardCommandId = commandId;
        Attempts++;
        NextActionAt = now + ForwardWait;
        AdvanceVersion();
    }

    public void AwaitClosure(Guid stockClose, Guid? paymentClose, DateTimeOffset now)
    {
        Phase = SagaPhase.Closing;
        StockCloseCommandId = stockClose;
        PaymentCloseCommandId = paymentClose;
        Attempts = 1;
        NextActionAt = now + _closureInitialWait;
    }

    public void RetryClosure(Guid? stockClose, Guid? paymentClose, DateTimeOffset now)
    {
        StockCloseCommandId = stockClose;
        PaymentCloseCommandId = paymentClose;
        Attempts = Math.Min(ResponseAttempts + 1, Attempts + 1);
        NextActionAt = now + (Attempts > ResponseAttempts
            ? _reconciliationWait
            : _closureInitialWait * (1 << (Attempts - 1)));
        AdvanceVersion();
    }

    public void ConfirmStockClosure() => StockClosed = true;
    public void ConfirmPaymentClosure() => PaymentClosed = true;
    public long AdvanceVersion() => ++Version;

    public void Complete()
    {
        Phase = SagaPhase.Completed;
        NextActionAt = null;
    }
}
