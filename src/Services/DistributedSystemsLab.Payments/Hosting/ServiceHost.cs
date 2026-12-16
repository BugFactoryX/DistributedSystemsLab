namespace DistributedSystemsLab.Payments.Hosting;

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

        builder.Services.AddDbContextFactory<PaymentsDbContext>((services, options) =>
        {
            var database = services.GetRequiredService<IOptions<DatabaseOptions>>().Value;
            PaymentsDbContext.Configure(options, database.CreateConnectionString(migrate));
        });
        builder.Services.AddSingleton(TimeProvider.System);
        builder.Services.AddScoped<PaymentOperations>();
        if (!migrate)
        {
            builder.Services.AddLabMessaging<PaymentsDbContext, ServiceOutbox, PaymentMessageHandler>(LabService.Payments);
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
}
