namespace DistributedSystemsLab.Orders.Persistence;

internal sealed record InitialReservationCommand(Guid OrderId, Guid OperationId, IReadOnlyList<OrderItemRequest> Items);
