namespace DistributedSystemsLab.Payments.Persistence.Migrations;

[DbContext(typeof(PaymentsDbContext))]
[Migration("20261215143157_RestrictRuntimePrivileges")]
public sealed class RestrictRuntimePrivileges : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            REVOKE ALL ON TABLE public.payment_operations FROM payments_runtime;
            GRANT SELECT, INSERT, UPDATE ON TABLE public.payment_operations TO payments_runtime;
            """);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            GRANT SELECT, INSERT, UPDATE, DELETE ON TABLE public.payment_operations TO payments_runtime;
            """);
    }
}
