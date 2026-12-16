namespace DistributedSystemsLab.IntegrationTests.Messaging;

internal sealed class MessagingLab(LabEnvironment environment, LabDocker docker)
{
    internal const string Orders = "orders";
    internal const string Inventory = "inventory";
    internal const string Payments = "payments";
    internal const string Broker = "rabbitmq";
    internal const string Postgres = "postgres";

    public LabEnvironment Environment { get; } = environment;

    public static async Task<MessagingLab> OpenAsync(CancellationToken cancellationToken)
    {
        var environment = new LabEnvironment();
        var docker = await environment.CheckTestProjectAsync(cancellationToken);
        return new MessagingLab(environment, docker);
    }

    public Task<string> ServiceAsync(string command, string service, CancellationToken cancellationToken) =>
        Environment.ComposeAsync(docker, cancellationToken, "--profile", "core", command, service);

    public async Task StartExistingAsync(string service, CancellationToken cancellationToken)
    {
        var owned = await ReadOwnedServiceAsync(service, cancellationToken);
        if (owned.Paused)
        {
            await Environment.DockerAsync(docker, cancellationToken, "container", "unpause", owned.Id);
        }
        else if (!owned.Running)
        {
            await Environment.DockerAsync(docker, cancellationToken, "container", "start", owned.Id);
        }
    }

    public Task<string> StartedAtAsync(string service, CancellationToken cancellationToken) =>
        Environment.DockerAsync(docker, cancellationToken, "inspect", "--format", "{{.State.StartedAt}}",
            $"{Environment.ProjectName}-{service}-1");

    public Task<string> SqlAsync(string database, string sql, CancellationToken cancellationToken) =>
        Environment.ComposeAsync(docker, cancellationToken, "exec", "-T", Postgres, "/bin/bash", "-ec",
            SqlScript, "--", database, sql);

    public Task<string> BrokerQueuesAsync(CancellationToken cancellationToken) =>
        Environment.ComposeAsync(docker, cancellationToken, "exec", "-T", Broker, "rabbitmqctl", "-q",
            "list_queues", "-p", "lab", "name", "messages");

    public async Task<string> SeedOfferAsync(CancellationToken cancellationToken, int onHand = 20, int unitPriceMinor = 250)
    {
        var sku = "TEST-" + Guid.NewGuid().ToString("N").ToUpperInvariant()[..10];
        await SqlAsync(Orders, $"""
            INSERT INTO public.offers ("Sku", "UnitPriceMinor", "Currency") VALUES ('{sku}', {unitPriceMinor}, 'USD')
            """, cancellationToken);
        await SqlAsync(Inventory, $"""
            INSERT INTO public.stock ("Sku", "OnHand", "Reserved", "Allocated") VALUES ('{sku}', {onHand}, 0, 0)
            """, cancellationToken);
        return sku;
    }

    public static string NewFixtureName() => "dsl-messaging-" + Guid.NewGuid().ToString("N");

    public async Task StartFaultAsync(
        string name, string service, string fault, Guid orderId, CancellationToken cancellationToken, Guid? peerOrder = null)
    {
        await Environment.ComposeAsync(docker, cancellationToken, "--profile", "core", "run", "--detach", "--no-deps",
            "--name", name, "--label", $"io.distributedsystemslab.test-project={Environment.ProjectName}",
            "-e", $"Broker__Fault={fault}", "-e", $"Broker__FaultOrderId={orderId:D}",
            "-e", $"Broker__PeerOrderId={peerOrder.GetValueOrDefault():D}", service);
    }

    public Task<string> FaultExitAsync(string name, CancellationToken cancellationToken) =>
        Environment.DockerAsync(docker, cancellationToken, "inspect", "--format", "{{.State.Status}}|{{.State.ExitCode}}", name);

    public Task<string> FaultLogsAsync(string name, CancellationToken cancellationToken) =>
        Environment.DockerAsync(docker, cancellationToken, "logs", "--tail", "100", name);

    public async Task RemoveFaultAsync(string name, CancellationToken cancellationToken)
    {
        var id = await Environment.DockerAsync(docker, cancellationToken, "container", "ls", "--all", "--quiet",
            "--filter", $"name=^{name}$",
            "--filter", $"label=io.distributedsystemslab.test-project={Environment.ProjectName}",
            "--filter", $"label=io.distributedsystemslab.workspace={docker.WorkspaceId}");
        if (!string.IsNullOrWhiteSpace(id))
        {
            await Environment.DockerAsync(docker, cancellationToken, "container", "rm", "--force", "--", id.Trim());
        }
    }

    public async Task RestoreAsync(string service, string? fixture = null)
    {
        try
        {
            if (fixture is not null)
            {
                using var removal = new CancellationTokenSource(TimeSpan.FromSeconds(45));
                await RemoveFaultAsync(fixture, removal.Token);
            }
        }
        finally
        {
            using var restoration = new CancellationTokenSource(TimeSpan.FromSeconds(60));
            await StartExistingAsync(service, restoration.Token);
            if (service == Broker)
            {
                await UntilAsync("The restarted RabbitMQ broker did not become ready.", async token =>
                    (await ReadOwnedServiceAsync(service, token)).Health == "healthy", restoration.Token);
            }
        }
    }

    public async Task ResumeAsync(string service)
    {
        using var cleanup = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        var owned = await ReadOwnedServiceAsync(service, cleanup.Token);
        if (owned.Paused)
        {
            await Environment.DockerAsync(docker, cleanup.Token, "container", "unpause", owned.Id);
        }
    }

    private async Task<OwnedService> ReadOwnedServiceAsync(string service, CancellationToken cancellationToken)
    {
        var name = $"{Environment.ProjectName}-{service}-1";
        const string format = """{{.Id}}|{{index .Config.Labels "io.distributedsystemslab.workspace"}}|{{index .Config.Labels "com.docker.compose.project"}}|{{index .Config.Labels "com.docker.compose.service"}}|{{.State.Running}}|{{.State.Paused}}|{{if .State.Health}}{{.State.Health.Status}}{{end}}""";
        var reported = await Environment.DockerAsync(docker, cancellationToken, "inspect", "--format", format, name);
        var fields = reported.Trim().Split('|');
        Assert.Equal(7, fields.Length);
        Assert.Equal(docker.WorkspaceId, fields[1]);
        Assert.Equal(Environment.ProjectName, fields[2]);
        Assert.Equal(service, fields[3]);
        return new OwnedService(fields[0], bool.Parse(fields[4]), bool.Parse(fields[5]), fields[6]);
    }

    private sealed record OwnedService(string Id, bool Running, bool Paused, string Health);

    public Task<string> LogsAsync(string service, CancellationToken cancellationToken) =>
        Environment.ComposeAsync(docker, cancellationToken, "--profile", "core", "logs", "--no-color", "--tail", "150", service);

    public static async Task UntilAsync(string expectation, Func<CancellationToken, Task<bool>> satisfied, CancellationToken cancellationToken)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(TimeSpan.FromSeconds(110));
        try
        {
            while (!await satisfied(limit.Token))
            {
                await Task.Delay(TimeSpan.FromMilliseconds(750), limit.Token);
            }
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new TimeoutException(expectation);
        }
    }

    private const string SqlScript = """
        export PGPASSWORD=$(cat /run/secrets/postgres_admin)
        exec psql --no-psqlrc --no-password --quiet --host=127.0.0.1 --username=lab_admin \
            --dbname="$1" --set=ON_ERROR_STOP=1 --tuples-only --no-align --command="$2"
        """;
}
