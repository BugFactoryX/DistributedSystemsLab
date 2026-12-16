namespace DistributedSystemsLab.Messaging;

public abstract class OutboundMessage
{
    protected OutboundMessage()
    {
    }

    protected OutboundMessage(Guid orderId, string messageType, DateTimeOffset occurredAt, string payload, Guid? causationId = null)
    {
        Id = Guid.NewGuid();
        OrderId = orderId;
        MessageType = messageType;
        SchemaVersion = 1;
        OccurredAt = occurredAt;
        Payload = payload;
        CausationId = causationId;
        var activity = Activity.Current;
        TraceParent = activity?.IdFormat == ActivityIdFormat.W3C ? activity.Id : null;
        TraceState = MessageEnvelope.FilterTraceState(activity?.TraceStateString);
    }

    protected OutboundMessage(string type, IOperationMessage data, DateTimeOffset now, Guid? causationId)
        : this(data.OrderId, type, now, JsonSerializer.Serialize(data, data.GetType(), MessageEnvelope.JsonOptions), causationId)
    {
    }

    public Guid Id { get; private set; }
    public Guid OrderId { get; private set; }
    public string MessageType { get; private set; } = string.Empty;
    public int SchemaVersion { get; private set; }
    public DateTimeOffset OccurredAt { get; private set; }
    public string Payload { get; private set; } = string.Empty;
    public Guid? CausationId { get; private set; }
    public string? TraceParent { get; private set; }
    public string? TraceState { get; private set; }
    public Guid? LeaseId { get; private set; }
    public DateTimeOffset? LeaseUntil { get; private set; }
    public int Attempts { get; private set; }
    public DateTimeOffset? NextAttemptAt { get; private set; }
    public DateTimeOffset? PublishedAt { get; private set; }
    public DateTimeOffset? FailedAt { get; private set; }
    public string? LastFailure { get; private set; }

    internal void Claim(Guid lease, DateTimeOffset expires)
    {
        LeaseId = lease;
        LeaseUntil = expires;
        Attempts++;
    }
}

public sealed class ServiceOutbox : OutboundMessage
{
    private ServiceOutbox()
    {
    }

    public ServiceOutbox(string type, IOperationMessage data, MessageEnvelope cause, DateTimeOffset now)
        : base(type, data, now, cause.Id)
    {
    }
}

public sealed class InboxMessage
{
    public Guid Id { get; private set; }
    public Guid OrderId { get; private set; }
    public Guid OperationId { get; private set; }
    public string MessageType { get; private set; } = string.Empty;
    public string Envelope { get; private set; } = string.Empty;
    public DateTimeOffset ProcessedAt { get; private set; }
}

internal sealed class InboxRetry
{
    public Guid Id { get; private set; }
    public DateTimeOffset NextAttemptAt { get; private set; }
}

public static class MessagePersistence
{
    public const string RequiredPrivileges = """
        has_table_privilege(to_regclass('public.outbox'), 'SELECT')
        AND has_table_privilege(to_regclass('public.outbox'), 'INSERT')
        AND has_column_privilege(to_regclass('public.outbox'), 'LeaseId', 'UPDATE')
        AND has_column_privilege(to_regclass('public.outbox'), 'LeaseUntil', 'UPDATE')
        AND has_column_privilege(to_regclass('public.outbox'), 'Attempts', 'UPDATE')
        AND has_column_privilege(to_regclass('public.outbox'), 'NextAttemptAt', 'UPDATE')
        AND has_column_privilege(to_regclass('public.outbox'), 'PublishedAt', 'UPDATE')
        AND has_column_privilege(to_regclass('public.outbox'), 'FailedAt', 'UPDATE')
        AND has_column_privilege(to_regclass('public.outbox'), 'LastFailure', 'UPDATE')
        AND has_table_privilege(to_regclass('public.inbox'), 'SELECT')
        AND has_table_privilege(to_regclass('public.inbox'), 'INSERT')
        AND has_table_privilege(to_regclass('public.inbox_retries'), 'SELECT')
        AND has_table_privilege(to_regclass('public.inbox_retries'), 'INSERT')
        AND has_table_privilege(to_regclass('public.inbox_retries'), 'DELETE')
        AND has_column_privilege(to_regclass('public.inbox_retries'), 'NextAttemptAt', 'UPDATE')
        """;

    public static bool IsDatabaseFailure(Exception error) =>
        error is DbException or DbUpdateException or TimeoutException ||
        error is InvalidOperationException { InnerException: { } inner } && IsDatabaseFailure(inner);

    public static void Configure<TMessage>(ModelBuilder model) where TMessage : OutboundMessage
    {
        model.Entity<TMessage>(outbox =>
        {
            outbox.ToTable("outbox");
            outbox.Property(message => message.Id).ValueGeneratedNever();
            outbox.Property(message => message.MessageType).HasMaxLength(64);
            outbox.Property(message => message.Payload).HasColumnType("jsonb");
            outbox.Property(message => message.TraceParent).HasMaxLength(128);
            outbox.Property(message => message.TraceState).HasMaxLength(512);
            outbox.Property(message => message.LastFailure).HasMaxLength(48);
            outbox.HasIndex(message => new { message.NextAttemptAt, message.OccurredAt })
                .HasFilter(""" "PublishedAt" IS NULL AND "FailedAt" IS NULL """)
                .HasDatabaseName("ix_outbox_pending");
        });
        model.Entity<InboxMessage>(inbox =>
        {
            inbox.ToTable("inbox");
            inbox.Property(message => message.Id).ValueGeneratedNever();
            inbox.Property(message => message.MessageType).HasMaxLength(64);
            inbox.Property(message => message.Envelope).HasColumnType("jsonb");
            inbox.HasIndex(message => new { message.OrderId, message.ProcessedAt });
        });
        model.Entity<InboxRetry>(retry =>
        {
            retry.ToTable("inbox_retries");
            retry.Property(entry => entry.Id).ValueGeneratedNever();
        });
    }
}
