namespace DistributedSystemsLab.IntegrationTests;

public sealed class BrokerAuthorizationTests
{
    private const ushort AmqpPort = 5672;
    private const ushort AccessRefused = 403;
    private const string OwnExchange = "lab.orders.out";
    private const string OwnQueue = "lab.orders.in";
    private const string ForeignExchange = "lab.inventory.out";
    private const string ForeignQueue = "lab.inventory.in";
    private const string RoutingKey = "lab.inventory.reserve-stock.v1";
    private const string ReplyRoutingKey = "lab.inventory.stock-reserved.v1";

    [Fact]
    public async Task BrokerAllowsOwnedOperationsAndRejectsForeignOperationsAsync()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var lab = new LabEnvironment();
        var docker = await lab.CheckTestProjectAsync(cancellationToken);
        var image = await lab.GetImageAsync(docker, "rabbitmq", cancellationToken);
        var password = CreateSecret();
        var inventoryPassword = CreateSecret();
        var startupScript = Path.Combine(lab.RepositoryRoot, "infra", "rabbitmq", "start.sh");
        await using var broker = lab.CreateProbe(docker, image)
            .WithEntrypoint("/bin/bash", "/lab/start.sh")
            .WithEnvironment("RABBITMQ_CONFIG_FILE", "/run/lab-broker/rabbitmq.conf")
            .WithEnvironment("RABBITMQ_SERVER_ADDITIONAL_ERL_ARGS", "+S 2:2")
            .WithEnvironment("RABBITMQ_CTL_ERL_ARGS", "+S 1:1")
            .WithTmpfsMount("/run/lab-broker")
            .WithPortBinding(AmqpPort, true)
            .WithCreateParameterModifier(parameters =>
            {
                var hostConfiguration = parameters.HostConfig
                    ?? throw new InvalidOperationException("The broker fixture is missing its host configuration.");
                hostConfiguration.PortBindings["5672/tcp"][0].HostIP = "127.0.0.1";
            })
            .WithResourceMapping(FilePath.Of(startupScript), FilePath.Of("/lab/start.sh"))
            .WithResourceMapping(Encoding.UTF8.GetBytes(password), FilePath.Of("/run/secrets/orders_broker"))
            .WithResourceMapping(Encoding.UTF8.GetBytes(inventoryPassword), FilePath.Of("/run/secrets/inventory_broker"))
            .WithResourceMapping(Encoding.UTF8.GetBytes(CreateSecret()), FilePath.Of("/run/secrets/payments_broker"))
            .WithWaitStrategy(Wait.ForUnixContainer().UntilCommandIsCompleted(
                "rabbitmq-diagnostics", "-q", "check_port_connectivity"))
            .Build();
        await broker.StartAsync(cancellationToken);

        // A project tag can be rebuilt between the preflight check and container creation.
        var deployed = await lab.DockerAsync(docker, cancellationToken, "container", "inspect", "--format", "{{.Image}}",
            $"{lab.ProjectName}-rabbitmq-1");
        var probe = await lab.DockerAsync(docker, cancellationToken, "container", "inspect", "--format", "{{.Image}}", broker.Id);
        Assert.Equal(deployed.Trim(), probe.Trim());

        var factory = new ConnectionFactory
        {
            HostName = "127.0.0.1",
            Port = broker.GetMappedPublicPort(AmqpPort),
            VirtualHost = "lab",
            UserName = "orders",
            Password = password,
            AutomaticRecoveryEnabled = false
        };
        await using var connection = await factory.CreateConnectionAsync(cancellationToken);
        var confirms = new CreateChannelOptions(publisherConfirmationsEnabled: true, publisherConfirmationTrackingEnabled: true);
        await using var channel = await connection.CreateChannelAsync(confirms, cancellationToken);
        factory.UserName = "inventory";
        factory.Password = inventoryPassword;
        await using var inventory = await factory.CreateConnectionAsync(cancellationToken);
        await using var inventoryChannel = await inventory.CreateChannelAsync(confirms, cancellationToken);
        var body = "permission probe"u8.ToArray();
        await channel.BasicPublishAsync(OwnExchange, RoutingKey, true, body, cancellationToken);
        var command = await inventoryChannel.BasicGetAsync(ForeignQueue, autoAck: true, cancellationToken);
        Assert.NotNull(command);
        Assert.Equal(body, command.Body.ToArray());
        await inventoryChannel.BasicPublishAsync(ForeignExchange, ReplyRoutingKey, true, body, cancellationToken);
        var received = await channel.BasicGetAsync(OwnQueue, autoAck: true, cancellationToken);
        Assert.NotNull(received);
        Assert.Equal(body, received.Body.ToArray());

        await using var foreignRead = await connection.CreateChannelAsync(cancellationToken: cancellationToken);
        var readDenied = await Assert.ThrowsAnyAsync<OperationInterruptedException>(
            () => foreignRead.BasicGetAsync(ForeignQueue, autoAck: true, cancellationToken));
        Assert.Equal(AccessRefused, readDenied.ShutdownReason?.ReplyCode);

        await using var foreignWrite = await connection.CreateChannelAsync(confirms, cancellationToken);
        var writeDenied = await Assert.ThrowsAnyAsync<OperationInterruptedException>(
            async () => await foreignWrite.BasicPublishAsync(ForeignExchange, RoutingKey, true, body, cancellationToken));
        Assert.Equal(AccessRefused, writeDenied.ShutdownReason?.ReplyCode);

        await using var configure = await connection.CreateChannelAsync(cancellationToken: cancellationToken);
        var configureDenied = await Assert.ThrowsAnyAsync<OperationInterruptedException>(
            () => configure.QueueDeclareAsync(OwnQueue, durable: true, exclusive: false, autoDelete: false,
                cancellationToken: cancellationToken));
        Assert.Equal(AccessRefused, configureDenied.ShutdownReason?.ReplyCode);
    }

    private static string CreateSecret()
    {
        return Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32));
    }

}
