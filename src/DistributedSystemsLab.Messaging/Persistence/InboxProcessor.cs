namespace DistributedSystemsLab.Messaging;

public enum InboxOutcome
{
    Applied,
    Duplicate,
    ConflictingIdentity
}

public sealed class InboxProcessor<TDatabase>(
    IDbContextFactory<TDatabase> contexts, IServiceScopeFactory scopes, TimeProvider clock)
    where TDatabase : DbContext
{
    public async Task<InboxOutcome> ProcessAsync(MessageRoute route, MessageEnvelope message, CancellationToken cancellationToken)
    {
        await using var database = await contexts.CreateDbContextAsync(cancellationToken);
        await using var transaction = await database.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken);
        var operation = OperationId(message);
        var envelope = JsonSerializer.Serialize(message, MessageEnvelope.JsonOptions);
        var inserted = await database.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO public.inbox ("Id", "OrderId", "OperationId", "MessageType", "Envelope", "ProcessedAt")
            VALUES ({message.Id}, {message.Subject}, {operation}, {route.Name}, CAST({envelope} AS jsonb), {clock.GetUtcNow()})
            ON CONFLICT ("Id") DO NOTHING
            """, cancellationToken);
        var result = InboxOutcome.Applied;
        if (inserted == 1)
        {
            await using var scope = scopes.CreateAsyncScope();
            var handler = scope.ServiceProvider.GetRequiredService<IMessageHandler<TDatabase>>();
            await handler.HandleAsync(database, route, message, cancellationToken);
            await database.SaveChangesAsync(cancellationToken);
        }
        else
        {
            var stored = await database.Set<InboxMessage>().Where(entry => entry.Id == message.Id)
                .Select(entry => entry.Envelope).SingleAsync(cancellationToken);
            using var prior = JsonDocument.Parse(stored);
            using var delivered = JsonDocument.Parse(envelope);
            result = JsonElement.DeepEquals(prior.RootElement, delivered.RootElement)
                ? InboxOutcome.Duplicate
                : InboxOutcome.ConflictingIdentity;
        }

        await database.Set<InboxRetry>().Where(entry => entry.Id == message.Id).ExecuteDeleteAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return result;
    }

    internal async Task WaitIfScheduledAsync(Guid id, CancellationToken cancellationToken)
    {
        await using var database = await contexts.CreateDbContextAsync(cancellationToken);
        var dueAt = await database.Set<InboxRetry>().Where(entry => entry.Id == id)
            .Select(entry => (DateTimeOffset?)entry.NextAttemptAt).SingleOrDefaultAsync(cancellationToken);
        if (dueAt - clock.GetUtcNow() is { Ticks: > 0 } delay)
        {
            await Task.Delay(delay, cancellationToken);
        }
    }

    internal async Task ScheduleAsync(Guid id, TimeSpan delay, CancellationToken cancellationToken)
    {
        await using var database = await contexts.CreateDbContextAsync(cancellationToken);
        await database.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO public.inbox_retries ("Id", "NextAttemptAt")
            SELECT {id}, {clock.GetUtcNow().Add(delay)}
            WHERE NOT EXISTS (SELECT 1 FROM public.inbox WHERE "Id" = {id})
            ON CONFLICT ("Id") DO UPDATE SET "NextAttemptAt" = GREATEST(inbox_retries."NextAttemptAt", EXCLUDED."NextAttemptAt")
            """, cancellationToken);
    }

    private static Guid OperationId(MessageEnvelope message)
    {
        if (message.Data.ValueKind != JsonValueKind.Object || !message.Data.TryGetProperty("operationId", out var property) ||
            property.ValueKind != JsonValueKind.String || !property.TryGetGuid(out var operation) || operation == Guid.Empty)
        {
            throw new InvalidMessageException("A versioned operation identity is required.");
        }

        return operation;
    }
}
