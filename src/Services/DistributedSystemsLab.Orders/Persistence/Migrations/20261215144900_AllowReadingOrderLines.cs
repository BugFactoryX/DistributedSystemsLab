namespace DistributedSystemsLab.Orders.Persistence.Migrations;

[DbContext(typeof(OrdersDbContext))]
[Migration("20261215144900_AllowReadingOrderLines")]
public sealed class AllowReadingOrderLines : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("GRANT SELECT ON TABLE public.order_lines TO orders_runtime;");
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("REVOKE SELECT ON TABLE public.order_lines FROM orders_runtime;");
    }
}
