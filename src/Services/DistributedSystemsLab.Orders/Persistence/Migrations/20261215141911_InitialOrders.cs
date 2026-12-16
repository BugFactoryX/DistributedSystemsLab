using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace DistributedSystemsLab.Orders.Persistence.Migrations;

/// <inheritdoc />
public partial class InitialOrders : Migration
{
    private static readonly string[] _offerSeedColumns = ["Sku", "Currency", "UnitPriceMinor"];
    private static readonly string[] _outboxUniqueColumns = ["OrderId", "MessageType"];

    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "offers",
            columns: table => new
            {
                Sku = table.Column<string>(type: "character varying(48)", maxLength: 48, nullable: false),
                UnitPriceMinor = table.Column<long>(type: "bigint", nullable: false),
                Currency = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_offers", x => x.Sku);
                table.CheckConstraint("ck_offers_price", " \"UnitPriceMinor\" BETWEEN 0 AND 1000000000 ");
            });

        migrationBuilder.CreateTable(
            name: "orders",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                AcceptedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                State = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                Currency = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: false),
                TotalMinor = table.Column<long>(type: "bigint", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_orders", x => x.Id);
                table.CheckConstraint("ck_orders_total", " \"TotalMinor\" >= 0 ");
            });

        migrationBuilder.CreateTable(
            name: "order_idempotency",
            columns: table => new
            {
                CallerId = table.Column<string>(type: "character varying(180)", maxLength: 180, nullable: false),
                Operation = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                Key = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                Fingerprint = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                OrderId = table.Column<Guid>(type: "uuid", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_order_idempotency_scope", x => new { x.CallerId, x.Operation, x.Key });
                table.ForeignKey(
                    name: "FK_order_idempotency_orders_OrderId",
                    column: x => x.OrderId,
                    principalTable: "orders",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "order_lines",
            columns: table => new
            {
                OrderId = table.Column<Guid>(type: "uuid", nullable: false),
                Sku = table.Column<string>(type: "character varying(48)", maxLength: 48, nullable: false),
                Quantity = table.Column<int>(type: "integer", nullable: false),
                UnitPriceMinor = table.Column<long>(type: "bigint", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_order_lines", x => new { x.OrderId, x.Sku });
                table.CheckConstraint("ck_order_lines_quantity_and_price", " \"Quantity\" > 0 AND \"UnitPriceMinor\" >= 0 ");
                table.ForeignKey(
                    name: "FK_order_lines_orders_OrderId",
                    column: x => x.OrderId,
                    principalTable: "orders",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "outbox",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                OrderId = table.Column<Guid>(type: "uuid", nullable: false),
                MessageType = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                SchemaVersion = table.Column<int>(type: "integer", nullable: false),
                OccurredAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                Payload = table.Column<string>(type: "jsonb", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_outbox", x => x.Id);
                table.ForeignKey(
                    name: "FK_outbox_orders_OrderId",
                    column: x => x.OrderId,
                    principalTable: "orders",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.InsertData(
            table: "offers",
            columns: _offerSeedColumns,
            values: new object[,]
            {
                { "LAB-BOOK", "USD", 1250L },
                { "LAB-PEN", "USD", 250L }
            });

        migrationBuilder.CreateIndex(
            name: "IX_order_idempotency_OrderId",
            table: "order_idempotency",
            column: "OrderId",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_outbox_OrderId_MessageType",
            table: "outbox",
            columns: _outboxUniqueColumns,
            unique: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "offers");

        migrationBuilder.DropTable(
            name: "order_idempotency");

        migrationBuilder.DropTable(
            name: "order_lines");

        migrationBuilder.DropTable(
            name: "outbox");

        migrationBuilder.DropTable(
            name: "orders");
    }
}
