namespace DistributedSystemsLab.Inventory.Reservations;

public enum ReservationOutcome
{
    Reserved,
    Allocated,
    Released,
    InsufficientStock,
    Conflict,
    NotReserved,
    InvalidRequest
}
