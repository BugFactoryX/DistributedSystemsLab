namespace DistributedSystemsLab.ArchitectureTests;

public sealed class ServiceBoundaryTests
{
    private static readonly string[] _approvedReferences =
    [
        "../../DistributedSystemsLab.Transport/DistributedSystemsLab.Transport.csproj",
        "../../DistributedSystemsLab.Messaging/DistributedSystemsLab.Messaging.csproj"
    ];

    [Fact]
    public void ServiceImplementationsOwnSeparateDeployablesAndReferenceOnlyApprovedTechnicalProjects()
    {
        var repository = FindRepository();
        Assembly[] services = [typeof(Order).Assembly, typeof(StockItem).Assembly, typeof(PaymentOperation).Assembly];
        Assert.Equal(3, services.Distinct().Count());
        foreach (var service in services)
        {
            var name = service.GetName().Name ?? throw new InvalidOperationException("Service assembly has no name.");
            var project = XDocument.Load(Path.Combine(repository, "src", "Services", name, name + ".csproj"));
            Assert.Equal("Microsoft.NET.Sdk.Web", project.Root?.Attribute("Sdk")?.Value);
            Assert.All(project.Descendants("ProjectReference"), reference =>
                Assert.Contains(reference.Attribute("Include")?.Value, _approvedReferences));
            Assert.DoesNotContain(service.GetReferencedAssemblies(),
                dependency => dependency.Name?.StartsWith("DistributedSystemsLab.", StringComparison.Ordinal) == true &&
                    dependency.Name is not ("DistributedSystemsLab.Transport" or "DistributedSystemsLab.Messaging"));
        }
    }

    [Fact]
    public void GatewayHasNoServiceImplementationReferences()
    {
        var project = XDocument.Load(Path.Combine(FindRepository(), "src", "DistributedSystemsLab.Gateway",
            "DistributedSystemsLab.Gateway.csproj"));
        Assert.Equal("Microsoft.NET.Sdk.Web", project.Root?.Attribute("Sdk")?.Value);
        var reference = Assert.Single(project.Descendants("ProjectReference"));
        Assert.Equal("../DistributedSystemsLab.Transport/DistributedSystemsLab.Transport.csproj", reference.Attribute("Include")?.Value);
    }

    [Fact]
    public void PersistenceTypesResideInTheirOwnerAssemblies()
    {
        Assert.Same(typeof(Order).Assembly, typeof(OrdersDbContext).Assembly);
        Assert.Same(typeof(StockItem).Assembly, typeof(InventoryDbContext).Assembly);
        Assert.Same(typeof(PaymentOperation).Assembly, typeof(PaymentsDbContext).Assembly);
        Assert.Same(typeof(Order).Assembly, typeof(OutboxMessage).Assembly);
    }

    private static string FindRepository()
    {
        for (var candidate = new DirectoryInfo(AppContext.BaseDirectory); candidate is not null; candidate = candidate.Parent)
        {
            if (File.Exists(Path.Combine(candidate.FullName, "DistributedSystemsLab.slnx")))
            {
                return candidate.FullName;
            }
        }

        throw new InvalidOperationException("Architecture checks must run from a source checkout.");
    }
}
