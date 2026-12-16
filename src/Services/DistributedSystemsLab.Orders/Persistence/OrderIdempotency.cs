namespace DistributedSystemsLab.Orders.Persistence;

public sealed class OrderIdempotency
{
    private OrderIdempotency()
    {
    }

    internal OrderIdempotency(OrderRequest request, string fingerprint, Guid orderId)
    {
        CallerId = request.CallerId;
        Operation = OrderOperation.PlaceOrder;
        Key = request.IdempotencyKey;
        Fingerprint = fingerprint;
        OrderId = orderId;
    }

    public string CallerId { get; private set; } = string.Empty;
    public OrderOperation Operation { get; private set; }
    public string Key { get; private set; } = string.Empty;
    public string Fingerprint { get; private set; } = string.Empty;
    public Guid OrderId { get; private set; }
}
