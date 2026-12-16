using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DistributedSystemsLab.Orders.Persistence.Migrations;

/// <inheritdoc />
public partial class DurableMessaging : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<int>(
            name: "Attempts",
            table: "outbox",
            type: "integer",
            nullable: false,
            defaultValue: 0);

        migrationBuilder.AddColumn<Guid>(
            name: "CausationId",
            table: "outbox",
            type: "uuid",
            nullable: true);

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "FailedAt",
            table: "outbox",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "LastFailure",
            table: "outbox",
            type: "character varying(48)",
            maxLength: 48,
            nullable: true);

        migrationBuilder.AddColumn<Guid>(
            name: "LeaseId",
            table: "outbox",
            type: "uuid",
            nullable: true);

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "LeaseUntil",
            table: "outbox",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "NextAttemptAt",
            table: "outbox",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "PublishedAt",
            table: "outbox",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "TraceParent",
            table: "outbox",
            type: "character varying(128)",
            maxLength: 128,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "TraceState",
            table: "outbox",
            type: "character varying(512)",
            maxLength: 512,
            nullable: true);

        migrationBuilder.CreateTable(
            name: "inbox",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                OrderId = table.Column<Guid>(type: "uuid", nullable: false),
                OperationId = table.Column<Guid>(type: "uuid", nullable: false),
                MessageType = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                Envelope = table.Column<string>(type: "jsonb", nullable: false),
                ProcessedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_inbox", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "inbox_retries",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                NextAttemptAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_inbox_retries", x => x.Id);
            });

        migrationBuilder.CreateIndex(
            name: "ix_outbox_pending",
            table: "outbox",
            columns: ["NextAttemptAt", "OccurredAt"],
            filter: " \"PublishedAt\" IS NULL AND \"FailedAt\" IS NULL ");

        migrationBuilder.CreateIndex(
            name: "IX_inbox_OrderId_ProcessedAt",
            table: "inbox",
            columns: ["OrderId", "ProcessedAt"]);
        migrationBuilder.Sql("""
            REVOKE ALL ON TABLE public.outbox, public.inbox, public.inbox_retries FROM orders_runtime;
            GRANT SELECT, INSERT ON TABLE public.outbox, public.inbox TO orders_runtime;
            GRANT UPDATE ("LeaseId", "LeaseUntil", "Attempts", "NextAttemptAt", "PublishedAt", "FailedAt", "LastFailure")
                ON TABLE public.outbox TO orders_runtime;
            GRANT SELECT, INSERT, DELETE ON TABLE public.inbox_retries TO orders_runtime;
            GRANT UPDATE ("NextAttemptAt") ON TABLE public.inbox_retries TO orders_runtime;
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("REVOKE SELECT ON TABLE public.outbox FROM orders_runtime;");

        migrationBuilder.DropTable(
            name: "inbox");

        migrationBuilder.DropTable(
            name: "inbox_retries");

        migrationBuilder.DropIndex(
            name: "ix_outbox_pending",
            table: "outbox");

        migrationBuilder.DropColumn(
            name: "Attempts",
            table: "outbox");

        migrationBuilder.DropColumn(
            name: "CausationId",
            table: "outbox");

        migrationBuilder.DropColumn(
            name: "FailedAt",
            table: "outbox");

        migrationBuilder.DropColumn(
            name: "LastFailure",
            table: "outbox");

        migrationBuilder.DropColumn(
            name: "LeaseId",
            table: "outbox");

        migrationBuilder.DropColumn(
            name: "LeaseUntil",
            table: "outbox");

        migrationBuilder.DropColumn(
            name: "NextAttemptAt",
            table: "outbox");

        migrationBuilder.DropColumn(
            name: "PublishedAt",
            table: "outbox");

        migrationBuilder.DropColumn(
            name: "TraceParent",
            table: "outbox");

        migrationBuilder.DropColumn(
            name: "TraceState",
            table: "outbox");
    }
}
