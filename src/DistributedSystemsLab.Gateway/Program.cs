var provision = args is ["--provision-identity"];
var check = args is ["--healthcheck"];
if (check)
{
    using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(4));
    using var client = new HttpClient(new SocketsHttpHandler { AllowAutoRedirect = false, UseProxy = false });
    using var response = await client.GetAsync("https://localhost:8443/health/ready", deadline.Token);
    Environment.ExitCode = response.IsSuccessStatusCode ? 0 : 1;
    return;
}

var builder = WebApplication.CreateBuilder(provision ? [] : args);
builder.Configuration.AddKeyPerFile("/run/secrets", optional: true);
builder.Logging.ClearProviders();
builder.Logging.AddJsonConsole(options => options.IncludeScopes = true);
builder.Logging.Configure(options => options.ActivityTrackingOptions =
    ActivityTrackingOptions.TraceId | ActivityTrackingOptions.SpanId);

if (provision)
{
    using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(90));
    Environment.ExitCode = await RealmProvisioning.RunAsync(builder.Configuration, deadline.Token);
    return;
}

GatewayHost.Configure(builder);
await using var app = builder.Build();
app.RequireApplicationTls();
app.UseAuthentication();
app.UseAuthorization();
app.MapHealthChecks("/health/live", new HealthCheckOptions { Predicate = _ => false });
app.MapHealthChecks("/health/ready");
app.MapReverseProxy();
await app.RunAsync();
