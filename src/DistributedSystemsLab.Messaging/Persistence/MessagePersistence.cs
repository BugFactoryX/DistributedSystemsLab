namespace DistributedSystemsLab.Messaging;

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
