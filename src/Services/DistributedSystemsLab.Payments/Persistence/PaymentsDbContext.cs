namespace DistributedSystemsLab.Payments.Persistence;

public sealed class PaymentsDbContext(DbContextOptions<PaymentsDbContext> options) : DbContext(options)
{
    public DbSet<PaymentOperation> Operations => Set<PaymentOperation>();

    public static void Configure(DbContextOptionsBuilder options, string connectionString)
    {
        options.UseNpgsql(connectionString, postgresql =>
            postgresql.MigrationsHistoryTable("__EFMigrationsHistory", "migration"));
    }

    protected override void OnModelCreating(ModelBuilder model)
    {
        MessagePersistence.Configure<ServiceOutbox>(model);
        model.Entity<PaymentOperation>(entity =>
        {
            entity.ToTable("payment_operations", table =>
            {
                table.HasCheckConstraint("ck_payment_request", """
                    ("AmountMinor" IS NULL AND "Currency" IS NULL AND "Simulation" IS NULL AND "State" = 'Reversed')
                    OR ("AmountMinor" IS NOT NULL AND "AmountMinor" > 0 AND "Currency" IS NOT NULL AND "Simulation" IS NOT NULL)
                    """);
                table.HasCheckConstraint("ck_payment_reversal", """
                    ("State" = 'Reversed') = ("ReversedAt" IS NOT NULL)
                    """);
            });
            entity.HasKey(operation => operation.OperationId);
            entity.Property(operation => operation.OperationId).ValueGeneratedNever();
            entity.Property(operation => operation.Currency).HasMaxLength(3);
            entity.Property(operation => operation.Simulation).HasConversion<string>().HasMaxLength(16);
            entity.Property(operation => operation.State).HasConversion<string>().HasMaxLength(16);
        });
    }
}
