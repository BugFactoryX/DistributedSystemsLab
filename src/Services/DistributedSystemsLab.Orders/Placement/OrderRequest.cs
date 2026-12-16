namespace DistributedSystemsLab.Orders.Placement;

public sealed record OrderRequest(string CallerId, string IdempotencyKey, IReadOnlyList<OrderItemRequest> Items);
