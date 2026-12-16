namespace DistributedSystemsLab.Orders.Placement;

public sealed class OrderLine
{
    private OrderLine()
    {
    }

    internal OrderLine(Guid orderId, OrderItemRequest item, OrderOffer offer)
    {
        OrderId = orderId;
        Sku = item.Sku;
        Quantity = item.Quantity;
        UnitPriceMinor = offer.UnitPriceMinor;
    }

    public Guid OrderId { get; private set; }
    public string Sku { get; private set; } = string.Empty;
    public int Quantity { get; private set; }
    public long UnitPriceMinor { get; private set; }
}
