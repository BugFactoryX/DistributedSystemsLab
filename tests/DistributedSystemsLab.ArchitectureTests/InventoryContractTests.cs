namespace DistributedSystemsLab.ArchitectureTests;

public sealed class InventoryContractTests
{
    [Fact]
    public void TheGeneratedProviderAndConsumerKnowV1AndIgnoreAnAdditiveField()
    {
        var provider = GetDescriptor(typeof(StockItem).Assembly);
        var consumer = GetDescriptor(typeof(Order).Assembly);
        Assert.Equal("distributedsystemslab.inventory.v1", provider.Package);
        Assert.Equal(provider.SerializedData, consumer.SerializedData);
        var operation = Assert.Single(Assert.Single(provider.Services).Methods);
        Assert.Equal("GetAvailability", operation.Name);
        Assert.Equal(1, operation.InputType.FindFieldByName("sku").FieldNumber);
        Assert.Equal(2, operation.OutputType.FindFieldByName("available_quantity").FieldNumber);

        byte[] v1 = [10, 3, 83, 75, 85];
        byte[] withOptionalField = [.. v1, 24, 1];
        var oldReader = operation.InputType.Parser;
        var sku = operation.InputType.FindFieldByName("sku").Accessor;
        Assert.Equal(sku.GetValue(oldReader.ParseFrom(v1)), sku.GetValue(oldReader.ParseFrom(withOptionalField)));
    }

    private static FileDescriptor GetDescriptor(Assembly assembly)
    {
        return assembly.GetType("DistributedSystemsLab.Contracts.Inventory.V1.AvailabilityReflection")
            ?.GetProperty("Descriptor")?.GetValue(null) as FileDescriptor
            ?? throw new InvalidOperationException("The generated Inventory contract is missing.");
    }
}
