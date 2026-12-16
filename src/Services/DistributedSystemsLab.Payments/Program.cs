var migrate = args is ["--migrate"];
var builder = WebApplication.CreateBuilder(migrate ? [] : args);
ServiceHost.Configure(builder, migrate);
await using var app = builder.Build();

if (migrate)
{
    using var deadline = new CancellationTokenSource(ServiceHost.MigrationTimeout);
    await using var scope = app.Services.CreateAsyncScope();
    var database = scope.ServiceProvider.GetRequiredService<PaymentsDbContext>();
    await database.Database.MigrateAsync(deadline.Token);
    return;
}

ServiceHost.MapHealth(app);
await app.RunAsync();
