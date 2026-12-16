namespace DistributedSystemsLab.Inventory.Persistence.Migrations;

[DbContext(typeof(InventoryDbContext))]
[Migration("20261215143157_RestrictRuntimePrivileges")]
public sealed class RestrictRuntimePrivileges : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            REVOKE ALL ON TABLE public.stock, public.reservations, public.reservation_lines FROM inventory_runtime;
            GRANT SELECT, UPDATE ON TABLE public.stock TO inventory_runtime;
            GRANT SELECT, INSERT, UPDATE ON TABLE public.reservations TO inventory_runtime;
            GRANT SELECT, INSERT ON TABLE public.reservation_lines TO inventory_runtime;
            """);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            GRANT SELECT, INSERT, UPDATE, DELETE ON TABLE public.stock, public.reservations, public.reservation_lines TO inventory_runtime;
            """);
    }
}
