namespace DistributedSystemsLab.IntegrationTests.Core;

internal sealed class ContextFactory<TContext>(Func<TContext> create) : IDbContextFactory<TContext>
    where TContext : DbContext
{
    public TContext CreateDbContext()
    {
        return create();
    }
}
