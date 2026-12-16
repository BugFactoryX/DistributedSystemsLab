namespace DistributedSystemsLab.IntegrationTests.Communication;

internal sealed class LabApi : IDisposable
{
    private readonly X509Certificate2 _root;
    private readonly HttpClient _identity;
    private readonly HttpClient _gateway;
    private readonly LabEnvironment _lab;

    public LabApi(LabEnvironment lab)
    {
        _lab = lab;
        _root = X509CertificateLoader.LoadCertificateFromFile(Path.Combine(lab.StateDirectory, "root-ca.crt"));
        _identity = CreateClient(new Uri($"https://localhost:{lab.IdentityPort}/realms/distributed-systems-lab/"));
        _gateway = CreateClient(new Uri($"https://localhost:{LabEnvironment.GatewayPort}/"));
    }

    public async Task<string> TokenAsync(string clientId, string secretName, CancellationToken cancellationToken)
    {
        var secret = await File.ReadAllTextAsync(_lab.SecretFile(secretName), cancellationToken);
        using var form = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["client_id"] = clientId,
            ["client_secret"] = secret,
            ["grant_type"] = "client_credentials"
        });
        using var response = await _identity.PostAsync("protocol/openid-connect/token", form, cancellationToken);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var document = await ReadAsync(response, cancellationToken);
        return document.RootElement.GetProperty("access_token").GetString()
            ?? throw new InvalidOperationException("The identity service did not issue an access token.");
    }

    public async Task<string> InteractiveTokenAsync(CancellationToken cancellationToken)
    {
        const string redirect = "http://127.0.0.1:49152/callback";
        const string client = "lab-interactive";
        var state = Guid.NewGuid().ToString("N");
        var verifier = WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(32));
        var challenge = WebEncoders.Base64UrlEncode(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));
        var authorization = QueryHelpers.AddQueryString("protocol/openid-connect/auth", new Dictionary<string, string?>
        {
            ["client_id"] = client,
            ["response_type"] = "code",
            ["scope"] = "openid",
            ["redirect_uri"] = redirect,
            ["state"] = state,
            ["code_challenge"] = challenge,
            ["code_challenge_method"] = "S256"
        });
        using var formPage = await _identity.GetAsync(authorization, cancellationToken);
        Assert.Equal(HttpStatusCode.OK, formPage.StatusCode);
        var html = await formPage.Content.ReadAsStringAsync(cancellationToken);
        var form = Regex.Match(html, """<form\b(?=[^>]*\bid="kc-form-login")[^>]*\baction="([^"]+)" """.TrimEnd(),
            RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
        var action = new Uri(WebUtility.HtmlDecode(form.Groups[1].Value));
        Assert.Equal(Uri.UriSchemeHttps, action.Scheme);
        Assert.Equal("localhost", action.IdnHost);
        Assert.Equal(_lab.IdentityPort, action.Port);
        Assert.StartsWith("/realms/distributed-systems-lab/login-actions/", action.AbsolutePath);

        using var signIn = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["username"] = "lab-learner",
            ["password"] = await File.ReadAllTextAsync(_lab.SecretFile("interactive_learner"), cancellationToken)
        });
        using var callback = await _identity.PostAsync(action, signIn, cancellationToken);
        Assert.Equal(HttpStatusCode.Redirect, callback.StatusCode);
        var location = Assert.IsType<Uri>(callback.Headers.Location, exactMatch: false);
        Assert.Equal(redirect, location.GetLeftPart(UriPartial.Path));
        var parameters = QueryHelpers.ParseQuery(location.Query);
        Assert.Equal(state, parameters["state"].ToString());
        var code = parameters["code"].ToString();
        Assert.False(string.IsNullOrEmpty(code), "The authorization code is required.");

        using var exchange = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["grant_type"] = "authorization_code",
            ["client_id"] = client,
            ["redirect_uri"] = redirect,
            ["code"] = code,
            ["code_verifier"] = verifier
        });
        using var response = await _identity.PostAsync("protocol/openid-connect/token", exchange, cancellationToken);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var tokens = await ReadAsync(response, cancellationToken);
        return tokens.RootElement.GetProperty("access_token").GetString()
            ?? throw new InvalidOperationException("The identity service did not issue an interactive access token.");
    }

    public async Task<HttpResponseMessage> GetAsync(string path, string? token, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        if (token is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        return await _gateway.SendAsync(request, cancellationToken);
    }

    public async Task<HttpResponseMessage> PlaceAsync(
        string key, string sku, int quantity, string token, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/orders")
        {
            Content = JsonContent.Create(new PlaceOrder([new Item(sku, quantity)]))
        };
        request.Headers.Add("Idempotency-Key", key);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return await _gateway.SendAsync(request, cancellationToken);
    }

    public async Task<HttpResponseMessage> CancelAsync(Guid orderId, string token, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/orders/{orderId:D}/cancel");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return await _gateway.SendAsync(request, cancellationToken);
    }

    public static async Task<JsonDocument> ReadAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        return await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
    }

    public bool Validate(X509Certificate2? certificate, SslPolicyErrors errors)
    {
        if (certificate is null || errors.HasFlag(SslPolicyErrors.RemoteCertificateNameMismatch) ||
            errors.HasFlag(SslPolicyErrors.RemoteCertificateNotAvailable))
        {
            return false;
        }

        using var chain = new X509Chain();
        chain.ChainPolicy.TrustMode = X509ChainTrustMode.CustomRootTrust;
        chain.ChainPolicy.CustomTrustStore.Add(_root);
        chain.ChainPolicy.RevocationMode = X509RevocationMode.NoCheck;
        chain.ChainPolicy.ApplicationPolicy.Add(new Oid("1.3.6.1.5.5.7.3.1"));
        return chain.Build(certificate);
    }

    public void Dispose()
    {
        _identity.Dispose();
        _gateway.Dispose();
        _root.Dispose();
    }

    private HttpClient CreateClient(Uri address)
    {
        var handler = new HttpClientHandler
        {
            AllowAutoRedirect = false,
            UseProxy = false,
            ServerCertificateCustomValidationCallback = (_, certificate, _, errors) => Validate(certificate, errors)
        };
        return new HttpClient(handler) { BaseAddress = address, Timeout = TimeSpan.FromSeconds(15) };
    }

    private sealed record PlaceOrder(IReadOnlyList<Item> Items);
    private sealed record Item(string Sku, int Quantity);
}
