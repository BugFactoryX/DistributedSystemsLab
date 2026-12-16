namespace DistributedSystemsLab.IntegrationTests.Saga;

internal sealed class DeferredOutbox(MessagingLab lab, string database, Guid orderId, string type) : IAsyncDisposable
{
    private readonly string _name = $"dsl_defer_{Guid.NewGuid():N}";

    public async Task InstallAsync(CancellationToken cancellationToken)
    {
        // The disposable database holds only the first matching owner response. Reissued commands use the live route.
        await lab.SqlAsync(database, $"""
            CREATE FUNCTION public.{_name}() RETURNS trigger LANGUAGE plpgsql SET search_path = pg_catalog AS $fixture$
            BEGIN
                IF NEW."OrderId" = '{orderId:D}' AND NEW."MessageType" = '{type}' AND NOT EXISTS (
                    SELECT 1 FROM public.outbox WHERE "OrderId" = NEW."OrderId" AND "MessageType" = NEW."MessageType")
                THEN
                    NEW."NextAttemptAt" := clock_timestamp() + interval '10 minutes';
                END IF;
                RETURN NEW;
            END; $fixture$;
            CREATE TRIGGER {_name} BEFORE INSERT ON public.outbox FOR EACH ROW EXECUTE FUNCTION public.{_name}();
            """, cancellationToken);
    }

    public async ValueTask DisposeAsync()
    {
        using var cleanup = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        await lab.SqlAsync(database, $"""
            DROP TRIGGER IF EXISTS {_name} ON public.outbox;
            DROP FUNCTION IF EXISTS public.{_name}();
            UPDATE public.outbox SET "NextAttemptAt" = NULL
            WHERE "Id" = (SELECT "Id" FROM public.outbox WHERE "OrderId" = '{orderId:D}' AND "MessageType" = '{type}'
                ORDER BY "OccurredAt", "Id" LIMIT 1) AND "NextAttemptAt" > clock_timestamp() + interval '1 minute';
            """, cleanup.Token);
    }
}
