var migrate = args is ["--migrate"];
var builder = WebApplication.CreateBuilder(migrate ? [] : args);
ServiceHost.Configure(builder, migrate);
await using var app = builder.Build();

if (migrate)
{
    using var deadline = new CancellationTokenSource(ServiceHost.MigrationTimeout);
    await using var scope = app.Services.CreateAsyncScope();
    var database = scope.ServiceProvider.GetRequiredService<OrdersDbContext>();
    await database.Database.MigrateAsync(deadline.Token);
    return;
}

ServiceHost.MapHealth(app);
app.UseExceptionHandler();
app.UseStatusCodePages();
app.RequireApplicationTls();
app.UseAuthentication();
app.UseAuthorization();
app.UseRateLimiter();
OrdersEndpoints.Map(app);
await app.RunAsync();
