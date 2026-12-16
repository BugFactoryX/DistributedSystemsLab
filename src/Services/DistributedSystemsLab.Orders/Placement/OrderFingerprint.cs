namespace DistributedSystemsLab.Orders.Placement;

public static class OrderFingerprint
{
    public const int MaximumCallerLength = 180;
    public const int MaximumKeyLength = 128;
    private const int MaximumItems = 100;
    private const int MaximumQuantity = 10_000;

    public static bool TryNormalize(OrderRequest request, out List<OrderItemRequest> orderedItems)
    {
        orderedItems = [];
        if (string.IsNullOrWhiteSpace(request.CallerId) || request.CallerId.Length > MaximumCallerLength ||
            string.IsNullOrWhiteSpace(request.IdempotencyKey) || request.IdempotencyKey.Length > MaximumKeyLength ||
            request.CallerId.Contains('\0') || request.IdempotencyKey.Contains('\0') ||
            request.Items is null || request.Items.Count is < 1 or > MaximumItems)
        {
            return false;
        }

        foreach (var item in request.Items)
        {
            if (item is null || string.IsNullOrEmpty(item.Sku) || item.Sku.Length > OrderOffer.MaximumSkuLength ||
                item.Sku.Any(value => !char.IsAsciiLetterOrDigit(value) && value is not ('-' or '_' or '.')) ||
                item.Quantity is < 1 or > MaximumQuantity ||
                orderedItems.Any(existing => StringComparer.Ordinal.Equals(existing.Sku, item.Sku)))
            {
                return false;
            }

            orderedItems.Add(item);
        }

        orderedItems.Sort((left, right) => StringComparer.Ordinal.Compare(left.Sku, right.Sku));
        return true;
    }

    public static string Compute(IReadOnlyList<OrderItemRequest> orderedItems)
    {
        using var buffer = new MemoryStream();
        using (var writer = new BinaryWriter(buffer, Encoding.UTF8, leaveOpen: true))
        {
            writer.Write(orderedItems.Count);
            foreach (var item in orderedItems)
            {
                writer.Write(item.Sku);
                writer.Write(item.Quantity);
            }
        }

        return Convert.ToHexString(SHA256.HashData(buffer.ToArray()));
    }
}
