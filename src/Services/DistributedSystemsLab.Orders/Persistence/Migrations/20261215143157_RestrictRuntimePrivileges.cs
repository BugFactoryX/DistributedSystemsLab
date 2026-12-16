namespace DistributedSystemsLab.Orders.Persistence.Migrations;

[DbContext(typeof(OrdersDbContext))]
[Migration("20261215143157_RestrictRuntimePrivileges")]
public sealed class RestrictRuntimePrivileges : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            REVOKE ALL ON TABLE public.orders, public.order_lines, public.order_idempotency, public.outbox, public.offers FROM orders_runtime;
            GRANT SELECT, INSERT ON TABLE public.orders, public.order_idempotency TO orders_runtime;
            GRANT INSERT ON TABLE public.order_lines, public.outbox TO orders_runtime;
            GRANT SELECT ON TABLE public.offers TO orders_runtime;
            """);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            GRANT SELECT, INSERT, UPDATE, DELETE ON TABLE public.orders, public.order_lines, public.order_idempotency, public.outbox, public.offers TO orders_runtime;
            """);
    }
}
