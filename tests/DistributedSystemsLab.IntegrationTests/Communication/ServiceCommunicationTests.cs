namespace DistributedSystemsLab.IntegrationTests.Communication;

[Collection("live lab services")]
public sealed class ServiceCommunicationTests
{
    private const string ProbeImage = "mcr.microsoft.com/dotnet/sdk:10.0.405@sha256:8e275ae10c1e25bad09a33afd15ae38a96fb8c7b7183b3a158a35d58e4dd46da";

    [Fact]
    public async Task InteractiveLearnerUsesAuthorizationCodeWithPkceAsync()
    {
        var cancellation = TestContext.Current.CancellationToken;
        var lab = new LabEnvironment();
        await lab.CheckTestProjectAsync(cancellation);
        using var api = new LabApi(lab);

        var token = await api.InteractiveTokenAsync(cancellation);
        using var catalog = await api.GetAsync("/api/v1/catalog", token, cancellation);

        Assert.Equal(HttpStatusCode.OK, catalog.StatusCode);
    }

    [Fact]
    public async Task GatewayReturnsTheOriginalReceiptAndEnforcesOwnershipAsync()
    {
        var cancellation = TestContext.Current.CancellationToken;
        var lab = new LabEnvironment();
        await lab.CheckTestProjectAsync(cancellation);
        using var api = new LabApi(lab);
        var owner = await api.TokenAsync("lab-orders", "orders_automation", cancellation);
        var other = await api.TokenAsync("lab-orders-other", "other_automation", cancellation);
        var reader = await api.TokenAsync("lab-orders-read", "read_automation", cancellation);
        var key = Guid.NewGuid().ToString("N");

        using var created = await api.PlaceAsync(key, "LAB-BOOK", 1, owner, cancellation);
        using var replayed = await api.PlaceAsync(key, "LAB-BOOK", 1, owner, cancellation);
        using var conflict = await api.PlaceAsync(key, "LAB-BOOK", 2, owner, cancellation);
        using var forbiddenWrite = await api.PlaceAsync(Guid.NewGuid().ToString("N"), "LAB-BOOK", 1, reader, cancellation);

        Assert.Equal(HttpStatusCode.Accepted, created.StatusCode);
        Assert.Equal(HttpStatusCode.Accepted, replayed.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, conflict.StatusCode);
        Assert.Equal("application/problem+json", conflict.Content.Headers.ContentType?.MediaType);
        Assert.Equal(HttpStatusCode.Forbidden, forbiddenWrite.StatusCode);
        var location = Assert.IsType<Uri>(created.Headers.Location, exactMatch: false);
        Assert.False(location.IsAbsoluteUri);
        Assert.Equal(location, replayed.Headers.Location);
        using var firstBody = await LabApi.ReadAsync(created, cancellation);
        using var replayBody = await LabApi.ReadAsync(replayed, cancellation);
        var orderId = firstBody.RootElement.GetProperty("orderId").GetGuid();
        Assert.Equal(orderId, replayBody.RootElement.GetProperty("orderId").GetGuid());
        Assert.Equal(firstBody.RootElement.GetProperty("acceptedAt").GetDateTimeOffset(),
            replayBody.RootElement.GetProperty("acceptedAt").GetDateTimeOffset());
        Assert.Equal($"/api/v1/orders/{orderId:D}", location.OriginalString);

        using var owned = await api.GetAsync(location.OriginalString, owner, cancellation);
        using var notOwned = await api.GetAsync(location.OriginalString, other, cancellation);
        using var ownEvents = await api.GetAsync(location.OriginalString + "/events", owner, cancellation);
        using var foreignEvents = await api.GetAsync(location.OriginalString + "/events", other, cancellation);
        Assert.Equal(HttpStatusCode.OK, owned.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, notOwned.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, foreignEvents.StatusCode);
        Assert.Equal(HttpStatusCode.OK, ownEvents.StatusCode);
        using var detail = await LabApi.ReadAsync(owned, cancellation);
        Assert.Equal("LAB-BOOK", detail.RootElement.GetProperty("items")[0].GetProperty("sku").GetString());
        using var events = await LabApi.ReadAsync(ownEvents, cancellation);
        Assert.Equal("OrderAccepted", events.RootElement[0].GetProperty("type").GetString());
    }

    [Fact]
    public async Task AuthorizedCatalogMakesAnActualAvailabilityCallAndPublishesTheVersionedContractAsync()
    {
        var cancellation = TestContext.Current.CancellationToken;
        var lab = new LabEnvironment();
        var docker = await lab.CheckTestProjectAsync(cancellation);
        using var api = new LabApi(lab);
        var reader = await api.TokenAsync("lab-orders-read", "read_automation", cancellation);

        using var readiness = await api.GetAsync("/health/ready", null, cancellation);
        using var catalog = await api.GetAsync("/api/v1/catalog", reader, cancellation);
        using var trace = new Activity("lab.availability.integration").SetIdFormat(ActivityIdFormat.W3C).Start();
        using var availability = await api.GetAsync("/api/v1/catalog/LAB-BOOK/availability", reader, cancellation);
        trace.Stop();
        using var unknown = await api.GetAsync("/api/v1/catalog/UNKNOWN/availability", reader, cancellation);
        using var contract = await api.GetAsync("/openapi/v1.json", reader, cancellation);

        Assert.Equal(HttpStatusCode.OK, readiness.StatusCode);
        Assert.Equal(HttpStatusCode.OK, catalog.StatusCode);
        Assert.Equal(HttpStatusCode.OK, availability.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
        Assert.Equal(HttpStatusCode.OK, contract.StatusCode);
        using var data = await LabApi.ReadAsync(availability, cancellation);
        Assert.Equal("LAB-BOOK", data.RootElement.GetProperty("sku").GetString());
        Assert.True(data.RootElement.GetProperty("availableQuantity").GetInt32() >= 0);
        using var schema = await LabApi.ReadAsync(contract, cancellation);
        var snapshotPath = Path.Combine(lab.RepositoryRoot, "contracts", "openapi", "orders", "v1.json");
        await using var saved = File.OpenRead(snapshotPath);
        using var snapshot = await JsonDocument.ParseAsync(saved, cancellationToken: cancellation);
        Assert.True(JsonElement.DeepEquals(snapshot.RootElement, schema.RootElement), "The live Orders contract differs from v1.json.");
        var paths = schema.RootElement.GetProperty("paths");
        var post = paths.GetProperty("/api/v1/orders").GetProperty("post");
        Assert.Contains(post.GetProperty("parameters").EnumerateArray(), parameter =>
            parameter.GetProperty("name").GetString() == "Idempotency-Key" && parameter.GetProperty("required").GetBoolean());
        Assert.True(post.GetProperty("responses").TryGetProperty("202", out _));
        Assert.True(post.GetProperty("responses").GetProperty("202").GetProperty("headers").TryGetProperty("Location", out _));
        Assert.True(post.GetProperty("responses").TryGetProperty("409", out _));
        var cancel = paths.GetProperty("/api/v1/orders/{orderId}/cancel").GetProperty("post");
        Assert.Equal("CancelOrderV1", cancel.GetProperty("operationId").GetString());
        Assert.True(cancel.GetProperty("responses").GetProperty("202").GetProperty("headers").TryGetProperty("Location", out _));
        Assert.True(paths.TryGetProperty("/api/v1/catalog/{sku}/availability", out _));

        var serviceCredential = await File.ReadAllTextAsync(lab.SecretFile("orders_service"), cancellation);
        var traceScope = $"\"TraceId\":\"{trace.TraceId.ToHexString()}\"";
        foreach (var service in new[] { "gateway", "orders", "inventory" })
        {
            var logs = await lab.ComposeAsync(docker, cancellation, "--profile", "core", "logs", "--no-color", "--tail", "400", service);
            Assert.True(logs.Contains(traceScope, StringComparison.Ordinal), $"The availability trace was missing from {service} diagnostics.");
            Assert.False(logs.Contains(reader, StringComparison.Ordinal), "A caller bearer token reached diagnostics.");
            Assert.False(logs.Contains(serviceCredential, StringComparison.Ordinal), "An inventory client credential reached diagnostics.");
        }
    }

    [Fact]
    public async Task GatewayRejectsAbsentWrongAudienceExpiredAndBadSignatureTokensAsync()
    {
        var cancellation = TestContext.Current.CancellationToken;
        var lab = new LabEnvironment();
        await lab.CheckTestProjectAsync(cancellation);
        using var api = new LabApi(lab);
        var valid = await api.TokenAsync("lab-orders-read", "read_automation", cancellation);
        var nonInventoryClient = await api.TokenAsync("infrastructure-probe", "identity_probe", cancellation);
        var shortLived = await api.TokenAsync("lab-orders-expiry", "expiry_automation", cancellation);
        var expiration = new JsonWebToken(shortLived).ValidTo;
        var remaining = expiration - DateTime.UtcNow + TimeSpan.FromMilliseconds(200);
        Assert.True(remaining < TimeSpan.FromSeconds(5), "The short-lived fixture token must expire promptly.");
        if (remaining > TimeSpan.Zero)
        {
            await Task.Delay(remaining, cancellation);
        }

        var signature = valid.LastIndexOf('.') + 1;
        var corrupted = valid[..signature] + (valid[signature] == 'A' ? 'B' : 'A') + valid[(signature + 1)..];

        foreach (var token in new[] { null, nonInventoryClient, shortLived, corrupted })
        {
            using var rejected = await api.GetAsync("/api/v1/catalog", token, cancellation);
            Assert.Equal(HttpStatusCode.Unauthorized, rejected.StatusCode);
        }
    }

    [Fact]
    public async Task InventoryGrpcRejectsOtherCallersAndValidatesItsTlsIdentityAsync()
    {
        var cancellation = TestContext.Current.CancellationToken;
        var lab = new LabEnvironment();
        var docker = await lab.CheckTestProjectAsync(cancellation);
        using var api = new LabApi(lab);
        var serviceToken = await api.TokenAsync("lab-orders-service", "orders_service", cancellation);
        var wrongAudience = await api.TokenAsync("lab-orders-read", "read_automation", cancellation);
        var wrongClient = await api.TokenAsync("lab-inventory-probe", "inventory_probe", cancellation);
        // The probe stays on the owned network and exercises the running Inventory host without publishing a port.
        byte[] request = [0, 0, 0, 0, 10, 10, 8, .. "LAB-BOOK"u8];
        await using var probe = lab.CreateProbe(docker, ProbeImage)
            .WithNetwork(lab.AvailabilityNetwork)
            .WithEntrypoint("/bin/sh", "-c", "exec sleep infinity")
            .WithResourceMapping(FilePath.Of(Path.Combine(lab.StateDirectory, "root-ca.crt")), FilePath.Of("/probe/ca.crt"))
            .WithResourceMapping(request, FilePath.Of("/probe/request.bin"))
            .WithResourceMapping(BearerHeader(serviceToken), FilePath.Of("/probe/service.curl"))
            .WithResourceMapping(BearerHeader(wrongAudience), FilePath.Of("/probe/audience.curl"))
            .WithResourceMapping(BearerHeader(wrongClient), FilePath.Of("/probe/client.curl"))
            .Build();
        await probe.StartAsync(cancellation);

        var result = await probe.ExecAsync(["/bin/bash", "-ec", ProbeGrpc], cancellation);
        Assert.True(result.ExitCode == 0, result.Stderr);
    }

    [Fact]
    public async Task AvailabilityReportsTheRealGrpcDeadlineAndRecoversAfterInventoryResumesAsync()
    {
        var cancellation = TestContext.Current.CancellationToken;
        var lab = new LabEnvironment();
        var docker = await lab.CheckTestProjectAsync(cancellation);
        using var api = new LabApi(lab);
        var caller = await api.TokenAsync("lab-orders", "orders_automation", cancellation);
        const string availability = "/api/v1/catalog/LAB-BOOK/availability";
        using var initial = await api.GetAsync(availability, caller, cancellation);
        Assert.Equal(HttpStatusCode.OK, initial.StatusCode);

        try
        {
            await lab.ComposeAsync(docker, cancellation, "--profile", "core", "pause", "inventory");
            var started = Stopwatch.GetTimestamp();
            var requests = Enumerable.Range(0, 16).Select(async _ =>
            {
                using var result = await api.GetAsync(availability, caller, cancellation);
                Assert.Equal("application/problem+json", result.Content.Headers.ContentType?.MediaType);
                using var problem = await LabApi.ReadAsync(result, cancellation);
                return (result.StatusCode, problem.RootElement.GetProperty("title").GetString());
            }).ToArray();
            using var accepted = await api.PlaceAsync(Guid.NewGuid().ToString("N"), "LAB-BOOK", 1, caller, cancellation);
            var outcomes = await Task.WhenAll(requests);
            Assert.Equal(HttpStatusCode.Accepted, accepted.StatusCode);
            Assert.Contains((HttpStatusCode.GatewayTimeout, "The inventory deadline expired."), outcomes);
            Assert.Contains((HttpStatusCode.ServiceUnavailable, "Inventory availability is at capacity."), outcomes);
            Assert.True(Stopwatch.GetElapsedTime(started) < TimeSpan.FromSeconds(12));
        }
        finally
        {
            using var cleanup = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            await lab.ComposeAsync(docker, cleanup.Token, "--profile", "core", "unpause", "inventory");
        }

        using var recovered = await api.GetAsync(availability, caller, cancellation);
        Assert.Equal(HttpStatusCode.OK, recovered.StatusCode);
    }

    [Fact]
    public async Task GatewayRequiresTheLabTrustRootAndTheCorrectTlsHostnameAsync()
    {
        var cancellation = TestContext.Current.CancellationToken;
        var lab = new LabEnvironment();
        await lab.CheckTestProjectAsync(cancellation);
        using var api = new LabApi(lab);
        using var untrusted = new HttpClient(new HttpClientHandler { UseProxy = false });
        await Assert.ThrowsAsync<HttpRequestException>(
            () => untrusted.GetAsync($"https://localhost:{LabEnvironment.GatewayPort}/health/live", cancellation));

        using var transport = new TcpClient();
        await transport.ConnectAsync("localhost", LabEnvironment.GatewayPort, cancellation);
        await using var tls = new SslStream(transport.GetStream(), leaveInnerStreamOpen: false,
            (_, certificate, _, errors) => api.Validate(certificate as X509Certificate2, errors));
        await Assert.ThrowsAsync<AuthenticationException>(() => tls.AuthenticateAsClientAsync(
            new SslClientAuthenticationOptions { TargetHost = "wrong.lab.invalid" }, cancellation));
    }

    private static byte[] BearerHeader(string token)
    {
        return Encoding.UTF8.GetBytes($"header = \"Authorization: Bearer {token}\"\n");
    }

    private const string ProbeGrpc = """
        set -euo pipefail
        grpc() {
            local host=$1
            shift
            curl --silent --show-error --noproxy '*' --proto '=https' --http2 --max-time 12 \
                --cacert /probe/ca.crt --header 'content-type: application/grpc' --header 'te: trailers' \
                --data-binary @/probe/request.bin --dump-header - --output /dev/null "$@" \
                "https://$host:8443/distributedsystemslab.inventory.v1.InventoryAvailability/GetAvailability"
        }
        expect() {
            local status=$1 code=$2 case_name=$3
            shift 3
            local headers
            headers=$(grpc inventory "$@")
            if ! grep -Eiq "^HTTP/2 $status([[:space:]]|$)|^grpc-status: $code([[:space:]]|$)" <<< "$headers"; then
                printf 'Inventory returned an unexpected result for the %s request.\n' "$case_name" >&2
                return 1
            fi
        }

        trusted=$(grpc inventory --config /probe/service.curl)
        grep -Eiq '^HTTP/2 200([[:space:]]|$)' <<< "$trusted"
        grep -Eiq '^grpc-status: 0([[:space:]]|$)' <<< "$trusted"
        expect 401 16 anonymous
        expect 401 16 wrong-audience --config /probe/audience.curl
        expect 403 7 wrong-client --config /probe/client.curl

        tls_status=0
        grpc wrong.lab.invalid --connect-to wrong.lab.invalid:8443:inventory:8443 --config /probe/service.curl \
            >/dev/null 2>&1 || tls_status=$?
        if [[ $tls_status != 60 ]]; then
            printf 'Inventory did not reject the hostname mismatch during TLS validation.\n' >&2
            exit 1
        fi
        """;
}
