namespace DistributedSystemsLab.UnitTests;

public sealed class MessagingContractTests
{
    [Theory]
    [InlineData("operationId")]
    [InlineData("OperationId")]
    public void ConflictingOperationIdentitiesAreRejectedBeforeHandling(string duplicateName)
    {
        var order = Guid.NewGuid();
        using var document = JsonDocument.Parse(
            $$"""{"orderId":"{{order:D}}","operationId":"{{Guid.NewGuid():D}}","{{duplicateName}}":"{{Guid.NewGuid():D}}"}""");
        var envelope = new MessageEnvelope(Guid.NewGuid(), "lab.payments.close-payment.v1", "urn:distributedsystemslab:orders",
            order, DateTimeOffset.UtcNow, order, null, null, null, document.RootElement);

        Assert.Throws<JsonException>(() => envelope.Read<OperationReferenceMessage>());
    }

    [Theory]
    [InlineData(MessageRoutes.CommitStock, "lab.inventory.commit-stock.v1", LabService.Inventory)]
    [InlineData(MessageRoutes.CloseStock, "lab.inventory.close-stock.v1", LabService.Inventory)]
    [InlineData(MessageRoutes.ClosePayment, "lab.payments.close-payment.v1", LabService.Payments)]
    public void SagaOperationCommandsUseVersionedOwnedRoutesAndStableIdentity(string name, string wireType, LabService recipient)
    {
        var order = Guid.NewGuid();
        var operation = Guid.NewGuid();
        using var document = JsonDocument.Parse(
            $$"""{"orderId":"{{order:D}}","operationId":"{{operation:D}}","optional":true}""");
        var route = Assert.IsType<MessageRoute>(MessageRoutes.ByType(wireType));
        var envelope = new MessageEnvelope(Guid.NewGuid(), route.Type, "urn:distributedsystemslab:orders",
            order, DateTimeOffset.UtcNow, order, null, null, null, document.RootElement);

        Assert.Equal(name, route.Name);
        Assert.Equal(LabService.Orders, route.Producer);
        Assert.Equal(recipient, route.Recipient);
        Assert.Equal(new OperationReferenceMessage(order, operation), envelope.Read<OperationReferenceMessage>());
        Assert.Throws<InvalidMessageException>(() => (envelope with { Subject = Guid.NewGuid() }).Read<OperationReferenceMessage>());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ReservationReadsTheLegacyAndAdditiveV1Payloads(bool legacy)
    {
        var order = Guid.NewGuid();
        var operation = Guid.NewGuid();
        var json = legacy
            ? $$"""{"OrderId":"{{order:D}}","OperationId":"{{operation:D}}","Items":[{"Sku":"LAB-BOOK","Quantity":2}]}"""
            : $$"""{"orderId":"{{order:D}}","operationId":"{{operation:D}}","items":[{"sku":"LAB-BOOK","quantity":2,"note":"extra"}],"extra":true}""";
        using var document = JsonDocument.Parse(json);
        var route = MessageRoutes.ByName(MessageRoutes.ReserveStock) ?? throw new InvalidOperationException("ReserveStock is missing.");
        var envelope = new MessageEnvelope(Guid.NewGuid(), route.Type, "urn:distributedsystemslab:orders",
            order, DateTimeOffset.UtcNow, order, null, null, null, document.RootElement);
        var request = envelope.Read<ReserveStockMessage>();
        Assert.Equal(LabService.Inventory, route.Recipient);
        Assert.Equal(order, request.OrderId);
        Assert.Equal(operation, request.OperationId);
        Assert.Equal(new StockItemMessage("LAB-BOOK", 2), Assert.Single(request.Items));

        var mismatch = envelope with { Subject = Guid.NewGuid() };
        Assert.Throws<InvalidMessageException>(() => mismatch.Read<ReserveStockMessage>());
    }
}
