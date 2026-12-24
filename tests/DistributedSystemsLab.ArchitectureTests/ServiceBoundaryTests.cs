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
    public void SharedTechnicalProjectsDoNotDependOnOtherLabProjects()
    {
        var repository = FindRepository();
        Assembly[] technicalProjects = [typeof(LabBearer).Assembly, typeof(MessageEnvelope).Assembly];
        foreach (var assembly in technicalProjects)
        {
            var name = assembly.GetName().Name ?? throw new InvalidOperationException("Technical assembly has no name.");
            var project = XDocument.Load(Path.Combine(repository, "src", name, name + ".csproj"));
            Assert.Empty(project.Descendants("ProjectReference"));
            Assert.DoesNotContain(assembly.GetReferencedAssemblies(),
                dependency => dependency.Name?.StartsWith("DistributedSystemsLab.", StringComparison.Ordinal) == true);
        }
    }

    [Fact]
    public void MessagingPreservesPublicTypeNamesAndWorkerLoggingCategories()
    {
        const string prefix = "DistributedSystemsLab.Messaging.";
        var assembly = typeof(MessageEnvelope).Assembly;
        string[] publicTypes =
        [
            "AuthorizePaymentMessage", "IMessageHandler`1", "IOperationMessage", "InboxMessage", "InboxOutcome",
            "InboxProcessor`1", "InvalidMessageException", "LabService", "MessageEnvelope", "MessagePersistence",
            "MessageRoute", "MessageRoutes", "MessagingRegistration", "MessagingTelemetry", "OperationReferenceMessage",
            "OperationResultMessage", "OutboundMessage", "ReserveStockMessage", "ServiceOutbox", "StockItemMessage"
        ];

        var exported = assembly.GetExportedTypes().Select(type => type.FullName).ToArray();

        Assert.All(publicTypes, name => Assert.Contains(prefix + name, exported));
        Assert.NotNull(assembly.GetType(prefix + "InboxConsumer`1"));
        Assert.NotNull(assembly.GetType(prefix + "OutboxRelay`2"));
    }

    [Fact]
    public void DeclaredMessageRoutesMatchTheVersionedSchemaAndProducer()
    {
        using var schema = JsonDocument.Parse(File.ReadAllText(Path.Combine(FindRepository(),
            "contracts", "messaging", "v1", "envelope.schema.json")));
        var operations = schema.RootElement.GetProperty("oneOf").EnumerateArray().SelectMany(branch =>
        {
            var properties = branch.GetProperty("properties");
            var source = properties.GetProperty("source").GetProperty("const").GetString();
            var type = properties.GetProperty("type");
            return type.TryGetProperty("const", out var value)
                ? [(Type: value.GetString(), Source: source)]
                : type.GetProperty("enum").EnumerateArray().Select(entry => (Type: entry.GetString(), Source: source));
        }).ToArray();

        var schemaRouteNames = operations.Select(operation =>
        {
            var route = Assert.IsType<MessageRoute>(MessageRoutes.ByType(Assert.IsType<string>(operation.Type)));
            Assert.Equal($"urn:distributedsystemslab:{MessageRoutes.ServiceName(route.Producer)}", operation.Source);
            Assert.Equal(route, MessageRoutes.ByName(route.Name));
            return route.Name;
        });
        var declaredRouteNames = typeof(MessageRoutes).GetFields(BindingFlags.Public | BindingFlags.Static)
            .Where(field => field.IsLiteral && field.FieldType == typeof(string))
            .Select(field => Assert.IsType<string>(field.GetRawConstantValue()));
        Assert.Equal(declaredRouteNames.Order(StringComparer.Ordinal), schemaRouteNames.Order(StringComparer.Ordinal));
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
