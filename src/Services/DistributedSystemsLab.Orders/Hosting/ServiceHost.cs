namespace DistributedSystemsLab.Orders.Hosting;

internal static class ServiceHost
{
    private const string ReadinessTag = "ready";
    private static readonly TimeSpan _readinessTimeout = TimeSpan.FromSeconds(5);
    public static TimeSpan MigrationTimeout { get; } = TimeSpan.FromMinutes(2);

    public static void Configure(WebApplicationBuilder builder, bool migrate)
    {
        builder.Configuration.AddKeyPerFile("/run/secrets", optional: true);
        builder.Services.AddOptions<DatabaseOptions>()
            .BindConfiguration(DatabaseOptions.SectionName)
            .Validate(options => options.IsValid(), "Database host, valid port, and password are required.")
            .ValidateOnStart();

        builder.Services.AddDbContextFactory<OrdersDbContext>((services, options) =>
        {
            var database = services.GetRequiredService<IOptions<DatabaseOptions>>().Value;
            OrdersDbContext.Configure(options, database.CreateConnectionString(migrate));
        });
        builder.Services.AddSingleton(TimeProvider.System);
        builder.Services.AddScoped<OrderPlacement>();
        if (!migrate)
        {
            ConfigureCommunication(builder.Services);
            builder.Services.AddSingleton<OrderCoordinator>();
            builder.Services.AddHostedService<SagaReconciliation>();
            builder.Services.AddLabMessaging<OrdersDbContext, OutboxMessage, OrdersMessageHandler>(LabService.Orders);
        }
        builder.Services.AddHealthChecks().AddCheck<DatabaseReadiness>(
            "owned database", tags: [ReadinessTag], timeout: _readinessTimeout);

        builder.Logging.ClearProviders();
        builder.Logging.AddJsonConsole(options => options.IncludeScopes = true);
        builder.Logging.Configure(options => options.ActivityTrackingOptions =
            ActivityTrackingOptions.TraceId | ActivityTrackingOptions.SpanId);
        builder.Services.AddOpenTelemetry()
            .ConfigureResource(resource => resource.AddService(ServiceTelemetry.ServiceName))
            .WithTracing(tracing => tracing.AddAspNetCoreInstrumentation().AddSource(ServiceTelemetry.ServiceName, MessagingTelemetry.Name))
            .WithMetrics(metrics => metrics.AddAspNetCoreInstrumentation().AddMeter(ServiceTelemetry.ServiceName, MessagingTelemetry.Name));
    }

    public static void MapHealth(WebApplication app)
    {
        app.MapHealthChecks("/health/live", new HealthCheckOptions { Predicate = _ => false });
        app.MapHealthChecks("/health/ready", new HealthCheckOptions
        {
            Predicate = check => check.Tags.Contains(ReadinessTag)
        });
    }

    private static void ConfigureCommunication(IServiceCollection services)
    {
        services.AddLabBearer(LabBearer.OrdersAudience, LabBearer.ReadOrders, LabBearer.WriteOrders);
        services.AddProblemDetails();
        services.AddRateLimiter(options =>
        {
            options.AddConcurrencyLimiter(OrdersEndpoints.AvailabilityAdmission, limiter =>
            {
                limiter.PermitLimit = 8;
                limiter.QueueLimit = 0;
            });
            options.OnRejected = (context, _) => new ValueTask(Results.Problem(
                statusCode: StatusCodes.Status503ServiceUnavailable,
                title: "Inventory availability is at capacity.").ExecuteAsync(context.HttpContext));
        });
        services.AddOpenApi(options =>
        {
            options.AddDocumentTransformer((document, _, _) =>
            {
                document.Info.Title = "DistributedSystemsLab Orders";
                document.Servers = [new OpenApiServer { Url = "/" }];
                document.Components ??= new OpenApiComponents();
                document.Components.SecuritySchemes ??= new Dictionary<string, IOpenApiSecurityScheme>();
                document.Components.SecuritySchemes["bearer"] = new OpenApiSecurityScheme
                {
                    Type = SecuritySchemeType.Http,
                    Scheme = "bearer",
                    BearerFormat = "JWT"
                };
                document.Security = [new OpenApiSecurityRequirement { [new OpenApiSecuritySchemeReference("bearer", document)] = [] }];
                return Task.CompletedTask;
            });
            options.AddOperationTransformer((operation, context, _) =>
            {
                var writesOrder = context.Description.HttpMethod == "POST";
                operation.Description = $"Required OAuth scope: {(writesOrder ? LabBearer.WriteOrders : LabBearer.ReadOrders)}.";
                operation.Responses ??= [];
                operation.Responses.TryAdd("401", new OpenApiResponse { Description = "A valid bearer access token is required." });
                operation.Responses.TryAdd("403", new OpenApiResponse { Description = "The access token lacks the required scope." });
                operation.Responses.TryAdd("426", new OpenApiResponse { Description = "The application route requires TLS." });
                if (writesOrder && operation.Responses.TryGetValue("202", out var accepted) && accepted is OpenApiResponse response)
                {
                    response.Headers ??= new Dictionary<string, IOpenApiHeader>();
                    response.Headers["Location"] = new OpenApiHeader
                    {
                        Description = operation.OperationId == "CancelOrderV1"
                            ? "The order resource URI for tracking the cancellation result."
                            : "The original order resource URI. Equivalent replays return the same URI.",
                        Required = true,
                        Schema = new OpenApiSchema { Type = JsonSchemaType.String, Format = "uri-reference" }
                    };
                }

                return Task.CompletedTask;
            });
        });
        services.AddScoped<OrdersQueries>();
        services.AddOptions<AvailabilityOptions>().BindConfiguration(AvailabilityOptions.SectionName)
            .Validate(options => options.IsValid(), "Inventory availability requires scoped HTTPS endpoints, credentials and a deadline.")
            .ValidateOnStart();
        services.AddHttpClient(InventoryClient.TokenClient, client => client.Timeout = Timeout.InfiniteTimeSpan)
            .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler { AllowAutoRedirect = false, UseProxy = false });
        services.AddSingleton(provider =>
        {
            var options = provider.GetRequiredService<IOptions<AvailabilityOptions>>().Value;
            var address = options.Address ?? throw new InvalidOperationException("The Inventory endpoint is required.");
            return GrpcChannel.ForAddress(address, new GrpcChannelOptions
            {
                HttpHandler = new SocketsHttpHandler { AllowAutoRedirect = false, UseProxy = false },
                DisposeHttpClient = true
            });
        });
        services.AddSingleton(provider =>
            new InventoryAvailability.InventoryAvailabilityClient(provider.GetRequiredService<GrpcChannel>()));
        services.AddScoped<InventoryClient>();
    }
}
