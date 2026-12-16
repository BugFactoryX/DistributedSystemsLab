namespace DistributedSystemsLab.Orders.Placement;

public sealed record OrderReceipt(Guid OrderId, DateTimeOffset AcceptedAt, long TotalMinor, string Currency);
