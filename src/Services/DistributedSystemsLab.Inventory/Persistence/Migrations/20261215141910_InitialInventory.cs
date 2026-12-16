using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace DistributedSystemsLab.Inventory.Persistence.Migrations;

/// <inheritdoc />
public partial class InitialInventory : Migration
{
    private static readonly string[] _stockSeedColumns = ["Sku", "Allocated", "OnHand", "Reserved"];

    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "reservations",
            columns: table => new
            {
                OperationId = table.Column<Guid>(type: "uuid", nullable: false),
                State = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_reservations", x => x.OperationId);
            });

        migrationBuilder.CreateTable(
            name: "stock",
            columns: table => new
            {
                Sku = table.Column<string>(type: "character varying(48)", maxLength: 48, nullable: false),
                OnHand = table.Column<int>(type: "integer", nullable: false),
                Reserved = table.Column<int>(type: "integer", nullable: false),
                Allocated = table.Column<int>(type: "integer", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_stock", x => x.Sku);
                table.CheckConstraint("ck_stock_quantities", " \"OnHand\" >= 0 AND \"Reserved\" >= 0 AND \"Allocated\" >= 0 AND \"Reserved\"::bigint + \"Allocated\" <= \"OnHand\" ");
            });

        migrationBuilder.CreateTable(
            name: "reservation_lines",
            columns: table => new
            {
                OperationId = table.Column<Guid>(type: "uuid", nullable: false),
                Sku = table.Column<string>(type: "character varying(48)", maxLength: 48, nullable: false),
                Quantity = table.Column<int>(type: "integer", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_reservation_lines", x => new { x.OperationId, x.Sku });
                table.CheckConstraint("ck_reservation_lines_quantity", " \"Quantity\" > 0 ");
                table.ForeignKey(
                    name: "FK_reservation_lines_reservations_OperationId",
                    column: x => x.OperationId,
                    principalTable: "reservations",
                    principalColumn: "OperationId",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.InsertData(
            table: "stock",
            columns: _stockSeedColumns,
            values: new object[,]
            {
                { "LAB-BOOK", 0, 20, 0 },
                { "LAB-PEN", 0, 50, 0 }
            });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "reservation_lines");

        migrationBuilder.DropTable(
            name: "stock");

        migrationBuilder.DropTable(
            name: "reservations");
    }
}
