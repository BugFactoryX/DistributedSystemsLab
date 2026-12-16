namespace DistributedSystemsLab.Inventory.Reservations;

public sealed class StockItem
{
    public const int MaximumSkuLength = 48;

    private StockItem()
    {
    }

    public StockItem(string sku, int onHand)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sku);
        ArgumentOutOfRangeException.ThrowIfNegative(onHand);
        Sku = sku;
        OnHand = onHand;
    }

    public string Sku { get; private set; } = string.Empty;
    public int OnHand { get; private set; }
    public int Reserved { get; private set; }
    public int Allocated { get; private set; }
    public int Available => OnHand - Reserved - Allocated;

    public bool CanReserve(int quantity)
    {
        return quantity > 0 && quantity <= Available;
    }

    internal void Reserve(int quantity)
    {
        if (!CanReserve(quantity))
        {
            throw new InvalidOperationException("The requested quantity exceeds available stock.");
        }

        Reserved += quantity;
    }

    internal void Allocate(int quantity)
    {
        Release(quantity, allocated: false);
        Allocated += quantity;
    }

    internal void Release(int quantity, bool allocated)
    {
        var assigned = allocated ? Allocated : Reserved;
        if (quantity <= 0 || quantity > assigned)
        {
            throw new InvalidOperationException("The requested quantity is not assigned to a reservation.");
        }

        if (allocated)
        {
            Allocated -= quantity;
        }
        else
        {
            Reserved -= quantity;
        }
    }
}
