namespace DistributedSystemsLab.UnitTests;

public sealed class DomainTests
{
    [Fact]
    public void EquivalentOrderDetailsHaveTheSameFingerprint()
    {
        var request = new OrderRequest("issuer|learner", "key", [new("LAB-BOOK", 2), new("LAB-PEN", 1)]);
        Assert.True(OrderFingerprint.TryNormalize(request, out var original));
        Assert.True(OrderFingerprint.TryNormalize(request with { Items = [new("LAB-PEN", 1), new("LAB-BOOK", 2)] },
            out var reordered));
        Assert.True(OrderFingerprint.TryNormalize(request with { Items = [new("LAB-PEN", 3), new("LAB-BOOK", 2)] },
            out var changed));
        Assert.Equal(OrderFingerprint.Compute(original), OrderFingerprint.Compute(reordered));
        Assert.NotEqual(OrderFingerprint.Compute(original), OrderFingerprint.Compute(changed));
    }

    [Fact]
    public void RepeatedSkuAndInvalidQuantityAreRejectedBeforeFingerprinting()
    {
        var duplicate = new OrderRequest("issuer|learner", "key", [new("LAB-PEN", 1), new("LAB-PEN", 2)]);
        Assert.False(OrderFingerprint.TryNormalize(duplicate, out _));
        Assert.False(OrderFingerprint.TryNormalize(duplicate with { Items = [new("LAB-PEN", 0)] }, out _));
    }

    [Theory]
    [InlineData(-1, false)]
    [InlineData(0, false)]
    [InlineData(5, true)]
    [InlineData(6, false)]
    public void StockAllowsOnlyPositiveQuantitiesWithinAvailability(int quantity, bool allowed)
    {
        var stock = new StockItem("LAB-BOOK", 5);
        Assert.Equal(allowed, stock.CanReserve(quantity));
    }

    [Theory]
    [InlineData(100, "USD", PaymentSimulation.Approve, true)]
    [InlineData(100, "USD", PaymentSimulation.Decline, true)]
    [InlineData(0, "USD", PaymentSimulation.Approve, false)]
    [InlineData(100, "usd", PaymentSimulation.Approve, false)]
    [InlineData(100, "USD", (PaymentSimulation)5, false)]
    public void AuthorizationsRequireAValidSyntheticRequest(
        long amount, string currency, PaymentSimulation simulation, bool valid)
    {
        var request = new AuthorizePaymentRequest(Guid.NewGuid(), amount, currency, simulation);
        Assert.Equal(valid, request.IsValid());
        Assert.False((request with { OperationId = Guid.Empty }).IsValid());
    }
}
