namespace DistributedSystemsLab.Orders.Placement;

public sealed record OrderAcceptance(OrderOutcome Outcome, OrderReceipt? Receipt = null);
