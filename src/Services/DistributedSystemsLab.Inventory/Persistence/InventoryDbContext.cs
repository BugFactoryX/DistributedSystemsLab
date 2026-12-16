namespace DistributedSystemsLab.Inventory.Persistence;

public sealed class InventoryDbContext(DbContextOptions<InventoryDbContext> options) : DbContext(options)
{
    public DbSet<StockItem> Stock => Set<StockItem>();
    public DbSet<StockReservation> Reservations => Set<StockReservation>();

    public static void Configure(DbContextOptionsBuilder options, string connectionString)
    {
        options.UseNpgsql(connectionString, postgresql =>
            postgresql.MigrationsHistoryTable("__EFMigrationsHistory", "migration"));
    }

    protected override void OnModelCreating(ModelBuilder model)
    {
        MessagePersistence.Configure<ServiceOutbox>(model);
        model.Entity<StockItem>(entity =>
        {
            entity.ToTable("stock", table => table.HasCheckConstraint("ck_stock_quantities",
                """ "OnHand" >= 0 AND "Reserved" >= 0 AND "Allocated" >= 0 AND "Reserved"::bigint + "Allocated" <= "OnHand" """));
            entity.HasKey(item => item.Sku);
            entity.Property(item => item.Sku).HasMaxLength(StockItem.MaximumSkuLength);
            entity.Ignore(item => item.Available);
            entity.HasData(new StockItem("LAB-BOOK", 20), new StockItem("LAB-PEN", 50));
        });

        model.Entity<StockReservation>(entity =>
        {
            entity.ToTable("reservations");
            entity.HasKey(reservation => reservation.OperationId);
            entity.Property(reservation => reservation.OperationId).ValueGeneratedNever();
            entity.Property(reservation => reservation.State).HasConversion<string>().HasMaxLength(16);
            entity.HasMany(reservation => reservation.Lines).WithOne().HasForeignKey(line => line.OperationId);
        });

        model.Entity<StockReservationLine>(entity =>
        {
            entity.ToTable("reservation_lines",
                table => table.HasCheckConstraint("ck_reservation_lines_quantity", """ "Quantity" > 0 """));
            entity.HasKey(line => new { line.OperationId, line.Sku });
            entity.Property(line => line.Sku).HasMaxLength(StockItem.MaximumSkuLength);
        });
    }
}
