namespace DistributedSystemsLab.Messaging.Persistence;

internal sealed class OutboxStore<TDatabase, TMessage>(
    IDbContextFactory<TDatabase> contexts, TimeProvider clock, IOptions<BrokerOptions> broker)
    where TDatabase : DbContext where TMessage : OutboundMessage
{
    private static readonly TimeSpan _lease = TimeSpan.FromSeconds(20);
    private static readonly TimeSpan _competingClaimLease = TimeSpan.FromSeconds(90);

    public async Task<TMessage?> ClaimAsync(CancellationToken cancellationToken)
    {
        await using var database = await contexts.CreateDbContextAsync(cancellationToken);
        await using var transaction = await database.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken);
        var now = clock.GetUtcNow();
        var rows = await database.Set<TMessage>().FromSqlInterpolated($"""
            SELECT * FROM public.outbox
            WHERE "PublishedAt" IS NULL AND "FailedAt" IS NULL
              AND ("NextAttemptAt" IS NULL OR "NextAttemptAt" <= {now})
              AND ("LeaseUntil" IS NULL OR "LeaseUntil" <= {now})
            ORDER BY "OccurredAt", "Id"
            LIMIT 1 FOR UPDATE SKIP LOCKED
            """).ToListAsync(cancellationToken);
        var message = rows.SingleOrDefault();
        if (message is not null)
        {
            var duration = broker.Value.MatchesFault(MessagingFault.HoldRelayClaim, message.OrderId) ? _competingClaimLease : _lease;
            message.Claim(Guid.NewGuid(), now.Add(duration));
            await database.SaveChangesAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
        return message;
    }

    public async Task WaitForPeerAsync(Guid orderId, CancellationToken cancellationToken)
    {
        await using var database = await contexts.CreateDbContextAsync(cancellationToken);
        while (!await database.Set<TMessage>().AnyAsync(row => row.OrderId == orderId && row.PublishedAt != null, cancellationToken))
        {
            await Task.Delay(TimeSpan.FromMilliseconds(350), cancellationToken);
        }
    }

    public async Task<bool> PublishedAsync(TMessage message, CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        await using var database = await contexts.CreateDbContextAsync(cancellationToken);
        return await LeaseQuery(database, message).ExecuteUpdateAsync(setters => setters
            .SetProperty(row => row.PublishedAt, now)
            .SetProperty(row => row.LeaseId, (Guid?)null)
            .SetProperty(row => row.LeaseUntil, (DateTimeOffset?)null)
            .SetProperty(row => row.LastFailure, (string?)null), cancellationToken) == 1;
    }

    public async Task RetryAsync(TMessage message, string failure, bool terminal, CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        var dueAt = now.Add(MessagingRetry.Delay(message.Attempts));
        await using var database = await contexts.CreateDbContextAsync(cancellationToken);
        await LeaseQuery(database, message).ExecuteUpdateAsync(setters => setters
            .SetProperty(row => row.NextAttemptAt, dueAt)
            .SetProperty(row => row.FailedAt, terminal ? now : (DateTimeOffset?)null)
            .SetProperty(row => row.LastFailure, failure)
            .SetProperty(row => row.LeaseId, (Guid?)null)
            .SetProperty(row => row.LeaseUntil, (DateTimeOffset?)null), cancellationToken);
    }

    private static IQueryable<TMessage> LeaseQuery(TDatabase database, TMessage message) =>
        database.Set<TMessage>().Where(row =>
            row.Id == message.Id && row.LeaseId == message.LeaseId && row.PublishedAt == null && row.FailedAt == null);
}
