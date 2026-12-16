namespace DistributedSystemsLab.UnitTests;

public sealed class BearerValidationTests
{
    private const string Issuer = "https://localhost:18446/realms/distributed-systems-lab";

    [Theory]
    [InlineData(true, true, true, true)]
    [InlineData(false, true, true, false)]
    [InlineData(true, false, true, false)]
    [InlineData(true, true, false, false)]
    public async Task TokenValidationPinsTheIssuerAudienceAndLifetimeAsync(
        bool correctIssuer, bool correctAudience, bool current, bool valid)
    {
        using var key = RSA.Create(2048);
        var signingKey = new RsaSecurityKey(key);
        var settings = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Bearer:Issuer"] = Issuer,
            ["Bearer:Discovery"] = "https://identity:8443/realms/distributed-systems-lab/.well-known/openid-configuration"
        }).Build();

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<IConfiguration>(settings);
        services.AddLabBearer(LabBearer.OrdersAudience, LabBearer.ReadOrders);
        using var provider = services.BuildServiceProvider();
        var validator = provider.GetRequiredService<IOptionsMonitor<JwtBearerOptions>>()
            .Get(JwtBearerDefaults.AuthenticationScheme).TokenValidationParameters.Clone();
        validator.IssuerSigningKey = signingKey;

        var now = DateTime.UtcNow;
        var handler = new JsonWebTokenHandler();
        var accessToken = handler.CreateToken(new SecurityTokenDescriptor
        {
            Issuer = correctIssuer ? Issuer : "https://localhost:18446/realms/foreign",
            Audience = correctAudience ? LabBearer.OrdersAudience : LabBearer.InventoryAudience,
            IssuedAt = now.AddMinutes(-3),
            NotBefore = now.AddMinutes(-3),
            Expires = current ? now.AddMinutes(2) : now.AddMinutes(-1),
            SigningCredentials = new SigningCredentials(signingKey, SecurityAlgorithms.RsaSha256),
            Subject = new ClaimsIdentity([new Claim("sub", "synthetic-learner")])
        });

        var result = await handler.ValidateTokenAsync(accessToken, validator);

        Assert.Equal(valid, result.IsValid);
    }
}
