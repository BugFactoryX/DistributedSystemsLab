namespace DistributedSystemsLab.Payments.Hosting;

internal sealed class DatabaseReadiness(IDbContextFactory<PaymentsDbContext> contextFactory) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(
        HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        await using var database = await contextFactory.CreateDbContextAsync(cancellationToken);
        var canRead = await database.Database
            .SqlQueryRaw<bool>($"""
                SELECT COALESCE(has_schema_privilege('public', 'USAGE')
                                    AND has_table_privilege(to_regclass('public.payment_operations'), 'SELECT')
                                    AND has_table_privilege(to_regclass('public.payment_operations'), 'INSERT')
                                    AND has_table_privilege(to_regclass('public.payment_operations'), 'UPDATE')
                                    AND {MessagePersistence.RequiredPrivileges}, false) AS "Value"
                """)
            .SingleAsync(cancellationToken);

        return canRead ? HealthCheckResult.Healthy() : HealthCheckResult.Unhealthy("The owned database is unavailable.");
    }
}
