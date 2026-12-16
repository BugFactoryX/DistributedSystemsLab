namespace DistributedSystemsLab.Orders.Placement;

public sealed class Order
{
    private Order()
    {
    }

    internal Order(Guid id, DateTimeOffset acceptedAt, string currency, List<OrderLine> lines)
    {
        Id = id;
        AcceptedAt = acceptedAt;
        State = OrderState.Pending;
        Currency = currency;
        Lines = lines;
        TotalMinor = lines.Sum(line => line.UnitPriceMinor * line.Quantity);
    }

    public Guid Id { get; private set; }
    public DateTimeOffset AcceptedAt { get; private set; }
    public OrderState State { get; private set; }
    public string Currency { get; private set; } = string.Empty;
    public long TotalMinor { get; private set; }
    public List<OrderLine> Lines { get; private set; } = [];

    internal void UpdateState(OrderState state) => State = state;
}
