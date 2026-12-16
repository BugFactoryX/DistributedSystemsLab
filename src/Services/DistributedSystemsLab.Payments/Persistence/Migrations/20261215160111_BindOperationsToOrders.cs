using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DistributedSystemsLab.Payments.Persistence.Migrations;

/// <inheritdoc />
public partial class BindOperationsToOrders : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<Guid>(
            name: "OrderId",
            table: "payment_operations",
            type: "uuid",
            nullable: true);

        migrationBuilder.Sql("""
            UPDATE public.payment_operations AS operation
            SET "OrderId" = verified."OrderId"
            FROM (
                SELECT "OperationId", min("OrderId"::text)::uuid AS "OrderId"
                FROM public.inbox
                WHERE "MessageType" = 'AuthorizePayment'
                GROUP BY "OperationId"
                HAVING count(DISTINCT "OrderId") = 1
            ) AS verified
            WHERE operation."OperationId" = verified."OperationId"
              AND operation."OrderId" IS NULL;
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "OrderId",
            table: "payment_operations");
    }
}
