namespace DistributedSystemsLab.Orders.Persistence;

public sealed class OrdersDbContext(DbContextOptions<OrdersDbContext> options) : DbContext(options)
{
    internal const string IdempotencyConstraint = "pk_order_idempotency_scope";

    public DbSet<Order> Orders => Set<Order>();
    public DbSet<OrderOffer> Offers => Set<OrderOffer>();
    public DbSet<OrderIdempotency> Idempotency => Set<OrderIdempotency>();
    public DbSet<OutboxMessage> Outbox => Set<OutboxMessage>();
    internal DbSet<OrderSaga> Sagas => Set<OrderSaga>();
    internal DbSet<SagaHistory> SagaEvents => Set<SagaHistory>();

    public static void Configure(DbContextOptionsBuilder options, string connectionString)
    {
        options.UseNpgsql(connectionString, postgresql =>
            postgresql.MigrationsHistoryTable("__EFMigrationsHistory", "migration"));
    }

    protected override void OnModelCreating(ModelBuilder model)
    {
        model.Entity<Order>(entity =>
        {
            entity.ToTable("orders", table =>
            {
                table.HasCheckConstraint("ck_orders_total", """ "TotalMinor" > 0 """);
                table.HasCheckConstraint("ck_orders_currency", """
                    "Currency" COLLATE "C" ~ '^[A-Z]{3}$'
                    """);
            });
            entity.Property(order => order.Id).ValueGeneratedNever();
            entity.Property(order => order.State).HasConversion<string>().HasMaxLength(32);
            entity.Property(order => order.Currency).HasMaxLength(OrderOffer.CurrencyLength);
            entity.HasMany(order => order.Lines).WithOne().HasForeignKey(line => line.OrderId);
        });

        model.Entity<OrderLine>(entity =>
        {
            entity.ToTable("order_lines", table => table.HasCheckConstraint("ck_order_lines_quantity_and_price",
                """ "Quantity" > 0 AND "UnitPriceMinor" >= 0 """));
            entity.HasKey(line => new { line.OrderId, line.Sku });
            entity.Property(line => line.Sku).HasMaxLength(OrderOffer.MaximumSkuLength);
        });

        model.Entity<OrderOffer>(entity =>
        {
            entity.ToTable("offers", table => table.HasCheckConstraint("ck_offers_price",
                $""" "UnitPriceMinor" BETWEEN 0 AND {OrderOffer.MaximumUnitPriceMinor} """));
            entity.HasKey(offer => offer.Sku);
            entity.Property(offer => offer.Sku).HasMaxLength(OrderOffer.MaximumSkuLength);
            entity.Property(offer => offer.Currency).HasMaxLength(OrderOffer.CurrencyLength);
            entity.HasData(new OrderOffer("LAB-BOOK", 1250, "USD"), new OrderOffer("LAB-PEN", 250, "USD"));
        });

        model.Entity<OrderIdempotency>(entity =>
        {
            entity.ToTable("order_idempotency");
            entity.HasKey(entry => new { entry.CallerId, entry.Operation, entry.Key }).HasName(IdempotencyConstraint);
            entity.Property(entry => entry.CallerId).HasMaxLength(OrderFingerprint.MaximumCallerLength);
            entity.Property(entry => entry.Operation).HasConversion<string>().HasMaxLength(32);
            entity.Property(entry => entry.Key).HasMaxLength(OrderFingerprint.MaximumKeyLength);
            entity.Property(entry => entry.Fingerprint).HasMaxLength(64);
            entity.HasOne<Order>().WithOne().HasForeignKey<OrderIdempotency>(entry => entry.OrderId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        MessagePersistence.Configure<OutboxMessage>(model);
        model.Entity<OutboxMessage>(entity =>
        {
            entity.HasIndex(message => new { message.OrderId, message.MessageType }).IsUnique()
                .HasFilter(""" "MessageType" = 'ReserveStock' AND "CausationId" IS NULL """);
            entity.HasOne<Order>().WithMany().HasForeignKey(message => message.OrderId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        model.Entity<OrderSaga>(entity =>
        {
            entity.ToTable("order_sagas", table => table.HasCheckConstraint("ck_order_saga_schedule",
                """ ("Phase" = 'Completed') = ("NextActionAt" IS NULL) AND "Version" >= 0 AND "Attempts" BETWEEN 1 AND 4 """));
            entity.HasKey(saga => saga.OrderId);
            entity.Property(saga => saga.OrderId).ValueGeneratedNever();
            entity.Property(saga => saga.Phase).HasConversion<string>().HasMaxLength(16);
            entity.Property(saga => saga.Version).IsConcurrencyToken();
            entity.HasIndex(saga => saga.NextActionAt).HasFilter(""" "NextActionAt" IS NOT NULL """);
            entity.HasOne<Order>().WithOne().HasForeignKey<OrderSaga>(saga => saga.OrderId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        model.Entity<SagaHistory>(entity =>
        {
            entity.ToTable("order_saga_history");
            entity.HasKey(entry => new { entry.OrderId, entry.Version });
            entity.Property(entry => entry.Kind).HasConversion<string>().HasMaxLength(32);
            entity.HasOne<OrderSaga>().WithMany().HasForeignKey(entry => entry.OrderId)
                .OnDelete(DeleteBehavior.Restrict);
        });
    }
}
