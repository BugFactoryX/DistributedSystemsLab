namespace DistributedSystemsLab.Orders.Communication;

internal sealed record AvailabilityResult(AvailabilityOutcome Outcome, int? AvailableQuantity = null);

internal enum AvailabilityOutcome
{
    Found,
    NotFound,
    DeadlineExceeded,
    Unavailable
}
