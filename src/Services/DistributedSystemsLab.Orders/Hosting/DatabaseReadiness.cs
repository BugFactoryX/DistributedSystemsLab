namespace DistributedSystemsLab.Orders.Hosting;

internal sealed class DatabaseReadiness(IDbContextFactory<OrdersDbContext> contextFactory) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(
        HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        await using var database = await contextFactory.CreateDbContextAsync(cancellationToken);
        var canRead = await database.Database
            .SqlQueryRaw<bool>($"""
                SELECT COALESCE(has_schema_privilege('public', 'USAGE')
                                    AND has_table_privilege(to_regclass('public.offers'), 'SELECT')
                                    AND has_table_privilege(to_regclass('public.orders'), 'SELECT')
                                    AND has_table_privilege(to_regclass('public.orders'), 'INSERT')
                                    AND has_column_privilege(to_regclass('public.orders'), 'State', 'UPDATE')
                                    AND has_table_privilege(to_regclass('public.order_lines'), 'INSERT')
                                    AND has_table_privilege(to_regclass('public.order_lines'), 'SELECT')
                                    AND has_table_privilege(to_regclass('public.order_idempotency'), 'SELECT')
                                    AND has_table_privilege(to_regclass('public.order_idempotency'), 'INSERT')
                                    AND has_table_privilege(to_regclass('public.order_sagas'), 'SELECT')
                                    AND has_table_privilege(to_regclass('public.order_sagas'), 'INSERT')
                                    AND has_column_privilege(to_regclass('public.order_sagas'), 'Phase', 'UPDATE')
                                    AND has_column_privilege(to_regclass('public.order_sagas'), 'Version', 'UPDATE')
                                    AND has_column_privilege(to_regclass('public.order_sagas'), 'Attempts', 'UPDATE')
                                    AND has_column_privilege(to_regclass('public.order_sagas'), 'NextActionAt', 'UPDATE')
                                    AND has_column_privilege(to_regclass('public.order_sagas'), 'ForwardCommandId', 'UPDATE')
                                    AND has_column_privilege(to_regclass('public.order_sagas'), 'PaymentOperationId', 'UPDATE')
                                    AND has_column_privilege(to_regclass('public.order_sagas'), 'StockCloseCommandId', 'UPDATE')
                                    AND has_column_privilege(to_regclass('public.order_sagas'), 'PaymentCloseCommandId', 'UPDATE')
                                    AND has_column_privilege(to_regclass('public.order_sagas'), 'StockClosed', 'UPDATE')
                                    AND has_column_privilege(to_regclass('public.order_sagas'), 'PaymentClosed', 'UPDATE')
                                    AND has_table_privilege(to_regclass('public.order_saga_history'), 'SELECT')
                                    AND has_table_privilege(to_regclass('public.order_saga_history'), 'INSERT')
                                    AND {MessagePersistence.RequiredPrivileges}, false) AS "Value"
                """)
            .SingleAsync(cancellationToken);

        return canRead ? HealthCheckResult.Healthy() : HealthCheckResult.Unhealthy("The owned database is unavailable.");
    }
}
