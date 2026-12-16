namespace DistributedSystemsLab.Orders.Persistence;

public sealed class OutboxMessage : OutboundMessage
{
    public const string ReserveStock = MessageRoutes.ReserveStock;

    private OutboxMessage()
    {
    }

    internal OutboxMessage(Order order, IReadOnlyList<OrderItemRequest> items)
        : base(order.Id, ReserveStock, order.AcceptedAt,
            JsonSerializer.Serialize(new InitialReservationCommand(order.Id, order.Id, items)))
    {
    }

    internal OutboxMessage(string type, IOperationMessage data, DateTimeOffset now, Guid? cause)
        : base(type, data, now, cause)
    {
    }
}
