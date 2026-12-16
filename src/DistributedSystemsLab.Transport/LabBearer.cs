namespace DistributedSystemsLab.Transport;

public static class LabBearer
{
    public const string OrdersAudience = "orders-api";
    public const string InventoryAudience = "inventory-api";
    public const string ReadOrders = "orders.read";
    public const string WriteOrders = "orders.write";
    public const string ReadAvailability = "inventory.availability";

    public static void AddLabBearer(this IServiceCollection services, string audience, params string[] scopes)
    {
        services.AddOptions<BearerOptions>().BindConfiguration(BearerOptions.SectionName)
            .Validate(options => options.IsValid(), "Issuer and internal discovery must be absolute HTTPS URLs.")
            .ValidateOnStart();

        services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer();
        services.AddOptions<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme)
            .Configure<IOptions<BearerOptions>>((jwt, configured) =>
            {
                var options = configured.Value;
                jwt.Authority = options.Issuer?.AbsoluteUri;
                jwt.MetadataAddress = options.Discovery?.AbsoluteUri
                    ?? throw new InvalidOperationException("The identity discovery endpoint is required.");
                jwt.RequireHttpsMetadata = true;
                jwt.MapInboundClaims = false;
                jwt.IncludeErrorDetails = false;
                jwt.BackchannelTimeout = TimeSpan.FromSeconds(5);
                jwt.BackchannelHttpHandler = new SocketsHttpHandler
                {
                    AllowAutoRedirect = false,
                    UseCookies = false,
                    UseProxy = false
                };
                jwt.TokenValidationParameters = new TokenValidationParameters
                {
                    ValidateIssuer = true,
                    ValidIssuer = options.Issuer?.AbsoluteUri,
                    ValidateAudience = true,
                    ValidAudience = audience,
                    IgnoreTrailingSlashWhenValidatingAudience = false,
                    ValidateIssuerSigningKey = true,
                    ValidateLifetime = true,
                    RequireExpirationTime = true,
                    RequireSignedTokens = true,
                    ValidAlgorithms = [SecurityAlgorithms.RsaSha256],
                    ClockSkew = TimeSpan.Zero
                };
                jwt.Events = new JwtBearerEvents
                {
                    OnTokenValidated = context =>
                    {
                        if (context.Principal?.FindFirstValue("typ") != "Bearer" ||
                            context.Principal.FindFirstValue(JwtRegisteredClaimNames.Iss) != options.Issuer?.AbsoluteUri ||
                            string.IsNullOrWhiteSpace(context.Principal.FindFirstValue(JwtRegisteredClaimNames.Sub)))
                        {
                            context.Fail("A subject-bound access token is required.");
                        }

                        return Task.CompletedTask;
                    }
                };
            });

        var authorization = services.AddAuthorizationBuilder();
        foreach (var scope in scopes)
        {
            authorization.AddPolicy(scope, policy => policy.RequireAuthenticatedUser()
                .RequireAssertion(context => context.User.FindAll("scope")
                    .SelectMany(claim => claim.Value.Split(' ', StringSplitOptions.RemoveEmptyEntries))
                    .Contains(scope, StringComparer.Ordinal)));
        }
    }

    public static string? SubjectKey(ClaimsPrincipal caller)
    {
        var issuer = caller.FindFirstValue(JwtRegisteredClaimNames.Iss);
        var subject = caller.FindFirstValue(JwtRegisteredClaimNames.Sub);
        return issuer is null || subject is null ? null : issuer + "|" + subject;
    }
}
