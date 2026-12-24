namespace DistributedSystemsLab.IntegrationTests.Core;

public sealed class CorePostgresFixture : IAsyncLifetime
{
    private const ushort PostgreSqlPort = 5432;
    private static readonly TimeSpan _startupTimeout = TimeSpan.FromMinutes(2);
    private readonly Dictionary<string, string> _passwords = [];
    private IContainer? _postgres;

    public ValueTask InitializeAsync() => InitializeAsync(ordersMigration: null);

    internal async ValueTask InitializeAsync(string? ordersMigration)
    {
        var cancellation = TestContext.Current.CancellationToken;
        var lab = new LabEnvironment();
        var docker = await lab.CheckTestProjectAsync(cancellation);
        var image = await lab.GetImageAsync(docker, "postgres", cancellation);

        var bootstrap = Path.Combine(lab.RepositoryRoot, "infra", "postgres", "bootstrap.sh");
        var builder = lab.CreateProbe(docker, image)
            .WithEnvironment("POSTGRES_USER", "lab_admin")
            .WithEnvironment("POSTGRES_DB", "postgres")
            .WithEnvironment("POSTGRES_PASSWORD_FILE", "/run/secrets/postgres_admin")
            .WithEnvironment("POSTGRES_INITDB_ARGS", "--auth-host=scram-sha-256")
            .WithResourceMapping(FilePath.Of(bootstrap), FilePath.Of("/lab/bootstrap.sh"))
            .WithPortBinding(PostgreSqlPort, true)
            .WithCreateParameterModifier(parameters =>
            {
                var hostConfiguration = parameters.HostConfig
                    ?? throw new InvalidOperationException("The PostgreSQL fixture is missing its host configuration.");
                hostConfiguration.PortBindings["5432/tcp"][0].HostIP = "127.0.0.1";
            })
            .WithWaitStrategy(Wait.ForUnixContainer().UntilCommandIsCompleted(
                "pg_isready", "-h", "127.0.0.1", "-U", "lab_admin", "-d", "postgres"));

        string[] names = ["postgres_admin", "identity_database", "orders_migrator", "orders_runtime",
            "inventory_migrator", "inventory_runtime", "payments_migrator", "payments_runtime"];
        foreach (var name in names)
        {
            var password = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32));
            _passwords.Add(name, password);
            builder = builder.WithResourceMapping(Encoding.UTF8.GetBytes(password), FilePath.Of($"/run/secrets/{name}"));
        }

        _postgres = builder.Build();
        // The Docker ownership and configuration commands each have their own bounded process lifetime.
        using var startup = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        startup.CancelAfter(_startupTimeout);
        var stage = "container readiness";
        try
        {
            await _postgres.StartAsync(startup.Token);
            stage = "database bootstrap";
            var result = await _postgres.ExecAsync(["bash", "-ec",
                "PGHOST=127.0.0.1 PGUSER=lab_admin PGDATABASE=postgres PGCONNECT_TIMEOUT=5 /bin/bash /lab/bootstrap.sh"],
                startup.Token);
            Assert.Equal(0, result.ExitCode);

            stage = "service migrations";
            await using var orders = Orders(migrate: true).CreateDbContext();
            await using var inventory = Inventory(migrate: true).CreateDbContext();
            await using var payments = Payments(migrate: true).CreateDbContext();
            await Task.WhenAll(orders.GetService<IMigrator>().MigrateAsync(ordersMigration, startup.Token), inventory.Database.MigrateAsync(startup.Token),
                payments.Database.MigrateAsync(startup.Token));
        }
        catch (OperationCanceledException error) when (!cancellation.IsCancellationRequested && startup.IsCancellationRequested)
        {
            await DisposeAsync();
            throw new TimeoutException($"PostgreSQL fixture exceeded {_startupTimeout.TotalSeconds} seconds during {stage}.", error);
        }
        catch
        {
            await DisposeAsync();
            throw;
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_postgres is not null)
        {
            await _postgres.DisposeAsync();
            _postgres = null;
        }
    }

    internal IDbContextFactory<OrdersDbContext> Orders(bool migrate = false)
    {
        var options = new DbContextOptionsBuilder<OrdersDbContext>();
        OrdersDbContext.Configure(options, ConnectionString("orders", migrate));
        return new ContextFactory<OrdersDbContext>(() => new OrdersDbContext(options.Options));
    }

    internal IDbContextFactory<InventoryDbContext> Inventory(bool migrate = false)
    {
        var options = new DbContextOptionsBuilder<InventoryDbContext>();
        InventoryDbContext.Configure(options, ConnectionString("inventory", migrate));
        return new ContextFactory<InventoryDbContext>(() => new InventoryDbContext(options.Options));
    }

    internal IDbContextFactory<PaymentsDbContext> Payments(bool migrate = false)
    {
        var options = new DbContextOptionsBuilder<PaymentsDbContext>();
        PaymentsDbContext.Configure(options, ConnectionString("payments", migrate));
        return new ContextFactory<PaymentsDbContext>(() => new PaymentsDbContext(options.Options));
    }

    internal string ConnectionString(string service, bool migrate)
    {
        var postgres = _postgres ?? throw new InvalidOperationException("PostgreSQL fixture has not started.");
        var role = service + (migrate ? "_migrator" : "_runtime");
        return new NpgsqlConnectionStringBuilder
        {
            Host = "127.0.0.1",
            Port = postgres.GetMappedPublicPort(PostgreSqlPort),
            Database = service,
            Username = role,
            Password = _passwords[role],
            Pooling = false,
            Timeout = 5
        }.ConnectionString;
    }
}
