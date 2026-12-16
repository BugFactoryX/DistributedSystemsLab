namespace DistributedSystemsLab.Inventory.Hosting;

internal sealed class DatabaseReadiness(IDbContextFactory<InventoryDbContext> contextFactory) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(
        HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        await using var database = await contextFactory.CreateDbContextAsync(cancellationToken);
        var canRead = await database.Database
            .SqlQueryRaw<bool>($"""
                SELECT COALESCE(has_schema_privilege('public', 'USAGE')
                                    AND has_table_privilege(to_regclass('public.stock'), 'SELECT')
                                    AND has_table_privilege(to_regclass('public.stock'), 'UPDATE')
                                    AND has_table_privilege(to_regclass('public.reservations'), 'SELECT')
                                    AND has_table_privilege(to_regclass('public.reservations'), 'INSERT')
                                    AND has_table_privilege(to_regclass('public.reservations'), 'UPDATE')
                                    AND has_table_privilege(to_regclass('public.reservation_lines'), 'SELECT')
                                    AND has_table_privilege(to_regclass('public.reservation_lines'), 'INSERT')
                                    AND {MessagePersistence.RequiredPrivileges}, false) AS "Value"
                """)
            .SingleAsync(cancellationToken);

        return canRead ? HealthCheckResult.Healthy() : HealthCheckResult.Unhealthy("The owned database is unavailable.");
    }
}
