using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DistributedSystemsLab.Orders.Persistence.Migrations;

/// <inheritdoc />
public partial class RequirePayableOrders : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropCheckConstraint(
            name: "ck_orders_total",
            table: "orders");

        migrationBuilder.AddCheckConstraint(
            name: "ck_orders_currency",
            table: "orders",
            sql: "\"Currency\" COLLATE \"C\" ~ '^[A-Z]{3}$'");

        migrationBuilder.AddCheckConstraint(
            name: "ck_orders_total",
            table: "orders",
            sql: " \"TotalMinor\" > 0 ");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropCheckConstraint(
            name: "ck_orders_currency",
            table: "orders");

        migrationBuilder.DropCheckConstraint(
            name: "ck_orders_total",
            table: "orders");

        migrationBuilder.AddCheckConstraint(
            name: "ck_orders_total",
            table: "orders",
            sql: " \"TotalMinor\" >= 0 ");
    }
}
