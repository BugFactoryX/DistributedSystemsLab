namespace DistributedSystemsLab.Payments.Authorizations;

public sealed class PaymentOperation
{
    private PaymentOperation()
    {
    }

    internal PaymentOperation(AuthorizePaymentRequest request, DateTimeOffset recordedAt, Guid? orderId = null)
    {
        OperationId = request.OperationId;
        OrderId = orderId;
        AmountMinor = request.AmountMinor;
        Currency = request.Currency;
        Simulation = request.Simulation;
        State = request.Simulation == PaymentSimulation.Approve ? PaymentState.Authorized : PaymentState.Declined;
        RecordedAt = recordedAt;
    }

    internal PaymentOperation(Guid operationId, DateTimeOffset recordedAt, Guid? orderId)
    {
        OperationId = operationId;
        OrderId = orderId;
        RecordedAt = recordedAt;
        Reverse(recordedAt);
    }

    public Guid OperationId { get; private set; }
    public Guid? OrderId { get; private set; }
    public long? AmountMinor { get; private set; }
    public string? Currency { get; private set; }
    public PaymentSimulation? Simulation { get; private set; }
    public PaymentState State { get; private set; }
    public DateTimeOffset RecordedAt { get; private set; }
    public DateTimeOffset? ReversedAt { get; private set; }

    internal void Reverse(DateTimeOffset reversedAt)
    {
        State = PaymentState.Reversed;
        ReversedAt = reversedAt;
    }

    internal bool Matches(AuthorizePaymentRequest request)
    {
        return AmountMinor is null ||
            (AmountMinor == request.AmountMinor && StringComparer.Ordinal.Equals(Currency, request.Currency) &&
             Simulation == request.Simulation);
    }
}
