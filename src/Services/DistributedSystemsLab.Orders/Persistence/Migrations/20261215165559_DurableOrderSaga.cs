using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DistributedSystemsLab.Orders.Persistence.Migrations;

/// <inheritdoc />
public partial class DurableOrderSaga : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "IX_outbox_OrderId_MessageType",
            table: "outbox");

        migrationBuilder.CreateTable(
            name: "order_sagas",
            columns: table => new
            {
                OrderId = table.Column<Guid>(type: "uuid", nullable: false),
                Phase = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                Version = table.Column<long>(type: "bigint", nullable: false),
                Attempts = table.Column<int>(type: "integer", nullable: false),
                NextActionAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                ForwardCommandId = table.Column<Guid>(type: "uuid", nullable: false),
                PaymentOperationId = table.Column<Guid>(type: "uuid", nullable: true),
                StockCloseCommandId = table.Column<Guid>(type: "uuid", nullable: true),
                PaymentCloseCommandId = table.Column<Guid>(type: "uuid", nullable: true),
                StockClosed = table.Column<bool>(type: "boolean", nullable: false),
                PaymentClosed = table.Column<bool>(type: "boolean", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_order_sagas", x => x.OrderId);
                table.CheckConstraint("ck_order_saga_schedule", " (\"Phase\" = 'Completed') = (\"NextActionAt\" IS NULL) AND \"Version\" >= 0 AND \"Attempts\" BETWEEN 1 AND 4 ");
                table.ForeignKey(
                    name: "FK_order_sagas_orders_OrderId",
                    column: x => x.OrderId,
                    principalTable: "orders",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "order_saga_history",
            columns: table => new
            {
                OrderId = table.Column<Guid>(type: "uuid", nullable: false),
                Version = table.Column<long>(type: "bigint", nullable: false),
                Kind = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                OccurredAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_order_saga_history", x => new { x.OrderId, x.Version });
                table.ForeignKey(
                    name: "FK_order_saga_history_order_sagas_OrderId",
                    column: x => x.OrderId,
                    principalTable: "order_sagas",
                    principalColumn: "OrderId",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_outbox_OrderId_MessageType",
            table: "outbox",
            columns: ["OrderId", "MessageType"],
            unique: true,
            filter: " \"MessageType\" = 'ReserveStock' AND \"CausationId\" IS NULL ");

        migrationBuilder.CreateIndex(
            name: "IX_order_sagas_NextActionAt",
            table: "order_sagas",
            column: "NextActionAt",
            filter: " \"NextActionAt\" IS NOT NULL ");

        migrationBuilder.Sql("""
            WITH legacy_payments AS (
                SELECT "OrderId",
                    CASE WHEN pg_input_is_valid("Payload"->>'operationId', 'uuid')
                        THEN NULLIF(("Payload"->>'operationId')::uuid, '00000000-0000-0000-0000-000000000000') END AS operation_id,
                    CASE WHEN pg_input_is_valid("Payload"->>'orderId', 'uuid')
                        THEN ("Payload"->>'orderId')::uuid END AS subject_id,
                    CASE WHEN jsonb_typeof("Payload"->'amountMinor') = 'number'
                            AND pg_input_is_valid("Payload"->>'amountMinor', 'bigint')
                        THEN ("Payload"->>'amountMinor')::bigint END AS amount,
                    "Payload"->>'currency' AS currency
                FROM public.outbox
                WHERE "MessageType" = 'AuthorizePayment'
            )
            INSERT INTO public.order_sagas ("OrderId", "Phase", "Version", "Attempts", "NextActionAt",
                "ForwardCommandId", "PaymentOperationId", "StockClosed", "PaymentClosed")
            SELECT purchase."Id",
                CASE WHEN legacy.operation_id IS NOT NULL AND (
                    legacy.subject_id IS DISTINCT FROM purchase."Id"
                    OR legacy.amount IS DISTINCT FROM purchase."TotalMinor"
                    OR legacy.currency IS DISTINCT FROM purchase."Currency")
                    THEN 'LegacyClosure' ELSE 'Reserving' END,
                0, 1, now(), command."Id", legacy.operation_id, false, false
            FROM public.orders AS purchase
            JOIN public.outbox AS command ON command."OrderId" = purchase."Id"
                AND command."MessageType" = 'ReserveStock' AND command."CausationId" IS NULL
            LEFT JOIN legacy_payments AS legacy ON legacy."OrderId" = purchase."Id"
            WHERE purchase."State" = 'Pending';

            DO $backfill$
            BEGIN
                IF EXISTS (
                    SELECT 1 FROM public.orders AS purchase
                    WHERE purchase."State" = 'Pending'
                        AND NOT EXISTS (SELECT 1 FROM public.order_sagas WHERE "OrderId" = purchase."Id"))
                THEN
                    RAISE EXCEPTION 'A pending order is missing its ETAP 3 initial reservation command.';
                END IF;
            END; $backfill$;

            GRANT UPDATE ("State") ON TABLE public.orders TO orders_runtime;
            GRANT SELECT, INSERT ON TABLE public.order_sagas, public.order_saga_history TO orders_runtime;
            GRANT UPDATE ("Phase", "Version", "Attempts", "NextActionAt", "ForwardCommandId", "PaymentOperationId",
                "StockCloseCommandId", "PaymentCloseCommandId", "StockClosed", "PaymentClosed")
                ON TABLE public.order_sagas TO orders_runtime;
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            DO $rollback$
            BEGIN
                IF EXISTS (SELECT 1 FROM public.order_sagas WHERE "Version" > 0) THEN
                    RAISE EXCEPTION 'Durable sagas have advanced. Use a coordinated restore of the pre-upgrade lab state.';
                END IF;
            END; $rollback$;
            REVOKE UPDATE ("State") ON TABLE public.orders FROM orders_runtime;
            """);

        migrationBuilder.DropTable(
            name: "order_saga_history");

        migrationBuilder.DropTable(
            name: "order_sagas");

        migrationBuilder.DropIndex(
            name: "IX_outbox_OrderId_MessageType",
            table: "outbox");

        migrationBuilder.CreateIndex(
            name: "IX_outbox_OrderId_MessageType",
            table: "outbox",
            columns: ["OrderId", "MessageType"],
            unique: true);
    }
}
