namespace DistributedSystemsLab.Orders.Hosting;

internal sealed class OrdersMessageHandler(OrderCoordinator coordinator) : IMessageHandler<OrdersDbContext>
{
    private static readonly JsonSerializerOptions _json = new(JsonSerializerDefaults.Web);

    public async Task HandleAsync(OrdersDbContext database, MessageRoute route, MessageEnvelope message, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var result = message.Read<OperationResultMessage>();
        var commandType = route.Name switch
        {
            MessageRoutes.StockReserved when result.Outcome == "reserved" => MessageRoutes.ReserveStock,
            MessageRoutes.StockRejected when result.Outcome is "insufficient-stock" or "closed" or "allocated" => MessageRoutes.ReserveStock,
            MessageRoutes.PaymentAuthorized when result.Outcome == "authorized" => MessageRoutes.AuthorizePayment,
            MessageRoutes.PaymentDeclined when result.Outcome is "declined" or "closed" => MessageRoutes.AuthorizePayment,
            MessageRoutes.StockCommitted when result.Outcome == "committed" => MessageRoutes.CommitStock,
            MessageRoutes.StockCommitRejected when result.Outcome is "not-reserved" or "insufficient-stock" or "closed" => MessageRoutes.CommitStock,
            MessageRoutes.StockClosed when result.Outcome == "closed" => MessageRoutes.CloseStock,
            MessageRoutes.PaymentClosed when result.Outcome == "closed" => MessageRoutes.ClosePayment,
            _ => null
        };
        if (commandType is null || (route.Producer == LabService.Inventory && result.OperationId != result.OrderId) ||
            message.CausationId is not { } cause || cause == Guid.Empty)
        {
            throw new InvalidMessageException("The business result is inconsistent with its event type.");
        }

        var payload = await database.Outbox.AsNoTracking().Where(command =>
                command.Id == cause && command.OrderId == result.OrderId && command.MessageType == commandType)
            .Select(command => command.Payload).SingleOrDefaultAsync(cancellationToken);
        if (payload is null || !MatchesOperation(payload, result.OperationId))
        {
            throw new InvalidMessageException("The business result does not refer to an originating command for this operation.");
        }

        AuthorizePaymentMessage? paymentTerms = null;
        if (commandType == MessageRoutes.AuthorizePayment)
        {
            paymentTerms = JsonSerializer.Deserialize<AuthorizePaymentMessage>(payload, _json);
            if (paymentTerms is null || paymentTerms.OrderId != result.OrderId || paymentTerms.OperationId != result.OperationId)
            {
                throw new InvalidMessageException("The business result does not refer to an authorization for this order.");
            }
        }

        await coordinator.ApplyResultAsync(database, route.Name, result, paymentTerms, message.Id, cancellationToken);
    }

    private static bool MatchesOperation(string payload, Guid operationId)
    {
        using var origin = JsonDocument.Parse(payload);
        var data = origin.RootElement;
        return data.ValueKind == JsonValueKind.Object &&
            (data.TryGetProperty("operationId", out var value) || data.TryGetProperty("OperationId", out value)) &&
            value.ValueKind == JsonValueKind.String && value.TryGetGuid(out var commandId) && commandId == operationId;
    }
}
