namespace DistributedSystemsLab.Inventory.Reservations;

public sealed record ReservationResult(Guid OperationId, ReservationOutcome Outcome);
