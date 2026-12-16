namespace DistributedSystemsLab.IntegrationTests.Core;

[Collection("live lab services")]
public sealed class CoreHostTests
{
    [Theory]
    [InlineData("orders", "outbox")]
    [InlineData("inventory", "reservations")]
    [InlineData("payments", "payment_operations")]
    public async Task HostServesHealthAndDetectsLossOfAnOwnedDatabasePrivilegeAsync(string service, string table)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var lab = new LabEnvironment();
        var docker = await lab.CheckTestProjectAsync(cancellationToken);
        var configuration = await lab.ComposeAsync(docker, cancellationToken, "--profile", "core", "config", "--format", "json");
        using var rendered = JsonDocument.Parse(configuration);
        var services = rendered.RootElement.GetProperty("services");
        AssertBoundary(services.GetProperty(service), service, migration: false);
        AssertBoundary(services.GetProperty(service + "-migrate"), service, migration: true);

        await lab.ComposeAsync(docker, cancellationToken, "--profile", "core", "exec", "-T", service,
            "bash", "-ec", HealthProbe, "--", "200");
        try
        {
            await ChangeGrantAsync(lab, docker, service, table, grant: false, cancellationToken);
            await lab.ComposeAsync(docker, cancellationToken, "--profile", "core", "exec", "-T", service,
                "bash", "-ec", HealthProbe, "--", "503");
        }
        finally
        {
            using var cleanup = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            await ChangeGrantAsync(lab, docker, service, table, grant: true, cleanup.Token);
        }

        await lab.ComposeAsync(docker, cancellationToken, "--profile", "core", "exec", "-T", service,
            "bash", "-ec", HealthProbe, "--", "200");
        var migration = await lab.ComposeAsync(docker, cancellationToken, "--profile", "core", "ps",
            "--all", "--format", "json", service + "-migrate");
        using var migrationStatus = JsonDocument.Parse(migration.Trim());
        var migrationContainer = migrationStatus.RootElement.ValueKind == JsonValueKind.Array
            ? Assert.Single(migrationStatus.RootElement.EnumerateArray())
            : migrationStatus.RootElement;
        Assert.Equal("exited", migrationContainer.GetProperty("State").GetString());
        Assert.Equal(0, migrationContainer.GetProperty("ExitCode").GetInt32());

        var stdout = await lab.ComposeAsync(docker, cancellationToken, "--profile", "core", "logs", "--no-color",
            service, service + "-migrate");
        var runtimeCredential = await File.ReadAllTextAsync(lab.SecretFile(service + "_runtime"), cancellationToken);
        var migrationCredential = await File.ReadAllTextAsync(lab.SecretFile(service + "_migrator"), cancellationToken);
        Assert.False(stdout.Contains(runtimeCredential, StringComparison.Ordinal), "The service runtime credential reached diagnostics.");
        Assert.False(stdout.Contains(migrationCredential, StringComparison.Ordinal), "The service migration credential reached diagnostics.");
    }

    private static void AssertBoundary(JsonElement container, string service, bool migration)
    {
        Assert.False(container.TryGetProperty("ports", out _));
        var role = migration ? "_migrator" : "_runtime";
        var permittedSecrets = new List<string> { service + role + ":Database__Password" };
        var permittedNetworks = new List<string> { "database" };
        if (!migration)
        {
            permittedSecrets.Add(service + "_broker:Broker__Password");
            permittedNetworks.Add("messaging");
        }

        if (!migration && service is "orders" or "inventory")
        {
            permittedSecrets.AddRange(["lab_ca:lab_ca", service + "_certificate:tls_certificate", service + "_key:tls_key"]);
            permittedNetworks.AddRange(["availability", "oidc"]);
            if (service == "orders")
            {
                permittedSecrets.Add("orders_service:Availability__ClientSecret");
                permittedNetworks.Add("ingress");
            }
        }

        var actualSecrets = container.GetProperty("secrets").EnumerateArray().Select(secret =>
        {
            const string secretDirectory = "/run/secrets/";
            var source = secret.GetProperty("source").GetString();
            var target = secret.TryGetProperty("target", out var path) ? path.GetString() : source;
            if (target?.StartsWith(secretDirectory, StringComparison.Ordinal) == true)
            {
                target = target[secretDirectory.Length..];
            }

            return source + ":" + target;
        });
        Assert.Equal(permittedSecrets.Order(), actualSecrets.Order());
        Assert.Equal(permittedNetworks.Order(), container.GetProperty("networks").EnumerateObject().Select(entry => entry.Name).Order());
    }

    private static Task<string> ChangeGrantAsync(
        LabEnvironment lab, LabDocker docker, string service, string table, bool grant, CancellationToken cancellationToken)
    {
        var sql = grant
            ? """GRANT INSERT ON TABLE public.:"table" TO :"role";"""
            : """REVOKE INSERT ON TABLE public.:"table" FROM :"role";""";
        return lab.ComposeAsync(docker, cancellationToken, "exec", "-T", "postgres", "bash", "-ec",
            ChangeGrant, "--", service, table, sql);
    }

    private const string ChangeGrant = """
        export PGPASSWORD=$(cat /run/secrets/postgres_admin)
        printf '%s\n' "$3" |
            psql --no-psqlrc --no-password --quiet --host=127.0.0.1 --username=lab_admin --dbname="$1" \
                --set=ON_ERROR_STOP=1 --set="table=$2" --set="role=${1}_runtime"
        """;

    private const string HealthProbe = """
        test -r /run/secrets/Database__Password
        test -z "$(printenv 'Database__Password' || true)"
        for path in /health/live /health/ready; do
            exec 3<>/dev/tcp/127.0.0.1/8080
            printf 'GET %s HTTP/1.1\r\nHost: localhost\r\nConnection: close\r\n\r\n' "$path" >&3
            read -r status <&3
            expected=200
            if [[ "$path" == /health/ready ]]; then
                expected="$1"
            fi
            [[ "$status" == "HTTP/1.1 $expected "* ]]
            exec 3>&-
        done
        """;
}
