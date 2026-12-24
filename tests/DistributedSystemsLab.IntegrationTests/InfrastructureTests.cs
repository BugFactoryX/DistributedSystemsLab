namespace DistributedSystemsLab.IntegrationTests;

public sealed class InfrastructureTests
{
    private static readonly string[] _serviceNames = ["orders", "inventory", "payments"];
    private readonly LabEnvironment _lab = new();

    [Theory]
    [InlineData("orders", "inventory")]
    [InlineData("inventory", "payments")]
    [InlineData("payments", "orders")]
    public async Task MigratorOwnsFixtureChangesAndRuntimeCannotCrossTheDatabaseBoundaryAsync(
        string service, string foreignService)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var docker = await _lab.CheckTestProjectAsync(cancellationToken);
        var migrator = service + "_migrator";
        var runtime = service + "_runtime";
        var fixtureTable = "fixture_" + Guid.NewGuid().ToString("N");
        var image = await _lab.GetImageAsync(docker, "postgres", cancellationToken);
        await using var probe = _lab.CreateProbe(docker, image)
            .WithNetwork(_lab.DatabaseNetwork)
            .WithEntrypoint("sleep")
            .WithCommand("infinity")
            .WithResourceMapping(FilePath.Of(_lab.SecretFile(migrator)), DirectoryPath.Of("/run/secrets/"))
            .WithResourceMapping(FilePath.Of(_lab.SecretFile(runtime)), DirectoryPath.Of("/run/secrets/"))
            .WithEnvironment("LAB_SERVICE", service)
            .WithEnvironment("LAB_FOREIGN_SERVICE", foreignService)
            .WithEnvironment("LAB_FIXTURE_TABLE", fixtureTable)
            .Build();
        await probe.StartAsync(cancellationToken);

        var result = await probe.ExecAsync(
            ["bash", "-euc", DatabaseProbe],
            cancellationToken);

        Assert.True(result.ExitCode == 0, $"The database ownership fixture for {service} failed with code {result.ExitCode}.");
        Assert.Equal("database ownership verified", result.Stdout.Trim());
    }

    [Fact]
    public async Task BrokerGrantsOnlyTheOwnedPublishAndConsumptionPermissionsAsync()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var docker = await _lab.CheckTestProjectAsync(cancellationToken);
        var response = await _lab.ComposeAsync(
            docker, cancellationToken, "exec", "-T", "rabbitmq", "rabbitmqctl", "-q",
            "list_permissions", "--vhost", "lab", "--formatter", "json");
        using var permissions = JsonDocument.Parse(response);
        var records = permissions.RootElement.EnumerateArray().ToArray();

        Assert.Equal(_serviceNames.Length, records.Length);
        foreach (var service in _serviceNames)
        {
            var record = Assert.Single(records, item => item.GetProperty("user").GetString() == service);
            Assert.Equal("^$", record.GetProperty("configure").GetString());
            Assert.Equal($"^lab[.]{service}[.]out$", record.GetProperty("write").GetString());
            Assert.Equal($"^lab[.]{service}[.]in$", record.GetProperty("read").GetString());
        }

        await _lab.ComposeAsync(docker, cancellationToken, "exec", "-T", "rabbitmq", "bash", "-ec",
            """
            for user in orders inventory payments; do
                rabbitmqctl -q authenticate_user "$user" "$(cat "/run/secrets/${user}_broker")" >/dev/null 2>&1
            done
            if rabbitmqctl -q authenticate_user inventory "$(cat /run/secrets/orders_broker)" >/dev/null 2>&1; then
                exit 1
            fi
            """);
    }

    [Fact]
    public async Task IdentityUsesTrustedTlsAndDoesNotLogSyntheticCredentialsOrTokensAsync()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var docker = await _lab.CheckTestProjectAsync(cancellationToken);
        using var trustRoot = X509CertificateLoader.LoadCertificateFromFile(
            Path.Combine(_lab.StateDirectory, "root-ca.crt"));
        var issuer = new Uri($"https://localhost:{_lab.IdentityPort}/realms/distributed-systems-lab/");
        using var handler = new HttpClientHandler
        {
            ServerCertificateCustomValidationCallback = (_, certificate, _, errors) =>
                ValidateLocalCertificate(certificate, errors, trustRoot)
        };
        using var client = new HttpClient(handler) { BaseAddress = issuer, Timeout = TimeSpan.FromSeconds(15) };
        using var discovery = await client.GetAsync(".well-known/openid-configuration", cancellationToken);
        Assert.Equal(HttpStatusCode.OK, discovery.StatusCode);
        await using var discoveryStream = await discovery.Content.ReadAsStreamAsync(cancellationToken);
        using var discoveryDocument = await JsonDocument.ParseAsync(discoveryStream, cancellationToken: cancellationToken);
        Assert.Equal(issuer.AbsoluteUri.TrimEnd('/'), discoveryDocument.RootElement.GetProperty("issuer").GetString());
        Assert.Equal(new Uri(issuer, "protocol/openid-connect/token").AbsoluteUri,
            discoveryDocument.RootElement.GetProperty("token_endpoint").GetString());

        var secret = await File.ReadAllTextAsync(_lab.SecretFile("identity_probe"), cancellationToken);
        using var validForm = CreateTokenForm(secret);
        using var valid = await client.PostAsync("protocol/openid-connect/token", validForm, cancellationToken);
        Assert.Equal(HttpStatusCode.OK, valid.StatusCode);
        await using var tokenStream = await valid.Content.ReadAsStreamAsync(cancellationToken);
        using var tokenDocument = await JsonDocument.ParseAsync(tokenStream, cancellationToken: cancellationToken);
        var accessToken = tokenDocument.RootElement.GetProperty("access_token").GetString();
        Assert.False(string.IsNullOrWhiteSpace(accessToken), "Keycloak did not issue a fixture token.");

        var rejectedSecret = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        using var invalidForm = CreateTokenForm(rejectedSecret);
        using var invalid = await client.PostAsync("protocol/openid-connect/token", invalidForm, cancellationToken);
        Assert.Equal(HttpStatusCode.Unauthorized, invalid.StatusCode);

        var logs = await _lab.ComposeAsync(docker, cancellationToken, "logs", "--no-color");
        Assert.False(logs.Contains(secret, StringComparison.Ordinal), "A fixture credential reached Compose diagnostics.");
        Assert.False(logs.Contains(rejectedSecret, StringComparison.Ordinal), "A rejected fixture credential reached Compose diagnostics.");
        Assert.False(logs.Contains(accessToken, StringComparison.Ordinal), "A fixture token reached Compose diagnostics.");
    }

    [Fact]
    public async Task CanonicalInfrastructureRestrictsSecretMountsAndHostPortsAsync()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var docker = await _lab.CheckTestProjectAsync(cancellationToken);
        var configuration = await _lab.ComposeAsync(docker, cancellationToken, "config", "--format", "json");
        using var document = JsonDocument.Parse(configuration);
        var services = document.RootElement.GetProperty("services");
        AssertServiceBoundary(services, "postgres", ["postgres_admin"]);
        AssertServiceBoundary(services, "postgres-bootstrap",
            ["postgres_admin", "orders_migrator", "orders_runtime", "inventory_migrator", "inventory_runtime",
                "payments_migrator", "payments_runtime", "identity_database"]);
        AssertServiceBoundary(services, "rabbitmq", ["orders_broker", "inventory_broker", "payments_broker"]);
        AssertServiceBoundary(services, "identity",
            ["identity_database", "oidc_bootstrap", "identity_probe", "identity_certificate", "identity_key"]);

        var identity = services.GetProperty("identity");
        var port = Assert.Single(identity.GetProperty("ports").EnumerateArray());
        Assert.Equal("127.0.0.1", port.GetProperty("host_ip").GetString());
        Assert.Equal(8443, port.GetProperty("target").GetInt32());
        foreach (var networkName in new[] { "database", "messaging" })
        {
            Assert.True(document.RootElement.GetProperty("networks").GetProperty(networkName).GetProperty("internal").GetBoolean());
        }

        await _lab.ComposeAsync(docker, cancellationToken, "exec", "-T", "postgres", "sh", "-ec",
            "test -r /run/secrets/postgres_admin && test ! -e /run/secrets/orders_runtime && test ! -e /run/secrets/identity_database");
        await _lab.ComposeAsync(docker, cancellationToken, "exec", "-T", "identity", "sh", "-ec",
            "test -r /run/secrets/identity_database && test ! -e /run/secrets/postgres_admin && test ! -e /run/secrets/orders_broker");
        await _lab.ComposeAsync(docker, cancellationToken, "exec", "-T", "rabbitmq", "sh", "-ec",
            "test -r /run/secrets/orders_broker && test ! -e /run/secrets/identity_probe && test ! -e /run/secrets/postgres_admin");

        var credentialNames = document.RootElement.GetProperty("secrets").EnumerateObject()
            .Select(secret => secret.Name)
            .Where(name => name is not ("lab_ca" or "identity_certificate" or "identity_key" or
                "orders_certificate" or "orders_key" or "inventory_certificate" or "inventory_key" or
                "gateway_certificate" or "gateway_key"));
        var credentials = new List<byte[]>();
        foreach (var name in credentialNames)
        {
            var credential = await File.ReadAllTextAsync(_lab.SecretFile(name), cancellationToken);
            Assert.True(Regex.IsMatch(credential, @"\A[0-9a-f]{64}\z", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1)),
                "A generated lab credential has an invalid format.");
            Assert.False(configuration.Contains(credential, StringComparison.Ordinal), "A credential reached rendered Compose configuration.");
            credentials.Add(Encoding.UTF8.GetBytes(credential));
        }

        foreach (var output in Directory.EnumerateFiles(AppContext.BaseDirectory, "*", SearchOption.AllDirectories))
        {
            var bytes = await File.ReadAllBytesAsync(output, cancellationToken);
            Assert.False(credentials.Any(credential => bytes.AsSpan().IndexOf(credential) >= 0),
                $"A credential reached build output {Path.GetFileName(output)}.");
        }
    }

    private static FormUrlEncodedContent CreateTokenForm(string secret)
    {
        return new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["grant_type"] = "client_credentials",
            ["client_id"] = "infrastructure-probe",
            ["client_secret"] = secret
        });
    }

    private static bool ValidateLocalCertificate(
        X509Certificate2? certificate, SslPolicyErrors errors, X509Certificate2 trustRoot)
    {
        if (certificate is null || errors.HasFlag(SslPolicyErrors.RemoteCertificateNameMismatch))
        {
            return false;
        }

        using var chain = new X509Chain();
        chain.ChainPolicy.TrustMode = X509ChainTrustMode.CustomRootTrust;
        chain.ChainPolicy.CustomTrustStore.Add(trustRoot);
        chain.ChainPolicy.RevocationMode = X509RevocationMode.NoCheck;
        return chain.Build(certificate);
    }

    private static void AssertServiceBoundary(JsonElement services, string serviceName, string[] allowedSecrets)
    {
        var service = services.GetProperty(serviceName);
        var actual = service.GetProperty("secrets").EnumerateArray()
            .Select(secret => secret.GetProperty("source").GetString())
            .Order(StringComparer.Ordinal)
            .ToArray();
        Assert.Equal(allowedSecrets.Order(StringComparer.Ordinal), actual);
        if (serviceName != "identity")
        {
            Assert.False(service.TryGetProperty("ports", out _), $"{serviceName} publishes a port.");
        }
    }

    private const string DatabaseProbe = """
        export PGHOST=postgres PGCONNECT_TIMEOUT=5
        migrator="${LAB_SERVICE}_migrator"
        runtime="${LAB_SERVICE}_runtime"
        db="$LAB_SERVICE"
        table="$LAB_FIXTURE_TABLE"

        run_sql() {
            local user=$1 database=$2
            shift 2
            PGPASSWORD="$(cat "/run/secrets/$user")" psql --no-psqlrc --no-password \
                --username="$user" --dbname="$database" --set=ON_ERROR_STOP=1 "$@"
        }

        cleanup() {
            run_sql "$migrator" "$db" --quiet --command="DROP TABLE IF EXISTS public.$table" >/dev/null 2>&1
        }
        trap cleanup EXIT

        run_sql "$migrator" "$db" --quiet \
            --command="BEGIN; CREATE TABLE public.$table (id integer primary key); INSERT INTO public.$table VALUES (1); COMMIT;" \
            >/dev/null 2>&1
        rows=$(run_sql "$runtime" "$db" --tuples-only --no-align --command="SELECT count(*) FROM public.$table" 2>/dev/null)
        test "$rows" = 1

        if run_sql "$runtime" "$db" --quiet --command="CREATE TABLE migration.$table (id integer)" >/dev/null 2>&1; then
            run_sql "$migrator" "$db" --quiet --command="DROP TABLE migration.$table" >/dev/null 2>&1
            exit 1
        fi

        if run_sql "$runtime" "$LAB_FOREIGN_SERVICE" --quiet --command='SELECT 1' >/dev/null 2>&1; then
            exit 1
        fi

        if run_sql "$migrator" "$LAB_FOREIGN_SERVICE" --quiet --command='SELECT 1' >/dev/null 2>&1; then
            exit 1
        fi

        printf 'database ownership verified\n'
        """;
}
