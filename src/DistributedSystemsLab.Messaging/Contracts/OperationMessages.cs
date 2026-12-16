namespace DistributedSystemsLab.Messaging;

public interface IOperationMessage
{
    Guid OrderId { get; }
    Guid OperationId { get; }
}

public sealed record StockItemMessage(string Sku, int Quantity);
public sealed record ReserveStockMessage(Guid OrderId, Guid OperationId, IReadOnlyList<StockItemMessage> Items) : IOperationMessage;
public sealed record AuthorizePaymentMessage(Guid OrderId, Guid OperationId, long AmountMinor, string Currency) : IOperationMessage;
public sealed record OperationReferenceMessage(Guid OrderId, Guid OperationId) : IOperationMessage;
public sealed record OperationResultMessage(Guid OrderId, Guid OperationId, string Outcome) : IOperationMessage;
