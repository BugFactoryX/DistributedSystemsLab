namespace DistributedSystemsLab.Orders.Placement;

public sealed class OrderOffer
{
    public const int MaximumSkuLength = 48;
    public const long MaximumUnitPriceMinor = 1_000_000_000;
    internal const int CurrencyLength = 3;

    private OrderOffer()
    {
    }

    internal OrderOffer(string sku, long unitPriceMinor, string currency)
    {
        Sku = sku;
        UnitPriceMinor = unitPriceMinor;
        Currency = currency;
    }

    public string Sku { get; private set; } = string.Empty;
    public long UnitPriceMinor { get; private set; }
    public string Currency { get; private set; } = string.Empty;
}
