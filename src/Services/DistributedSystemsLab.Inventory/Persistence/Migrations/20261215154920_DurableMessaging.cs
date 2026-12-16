using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DistributedSystemsLab.Inventory.Persistence.Migrations;

/// <inheritdoc />
public partial class DurableMessaging : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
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

        migrationBuilder.CreateTable(
            name: "outbox",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                OrderId = table.Column<Guid>(type: "uuid", nullable: false),
                MessageType = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                SchemaVersion = table.Column<int>(type: "integer", nullable: false),
                OccurredAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                Payload = table.Column<string>(type: "jsonb", nullable: false),
                CausationId = table.Column<Guid>(type: "uuid", nullable: true),
                TraceParent = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                TraceState = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: true),
                LeaseId = table.Column<Guid>(type: "uuid", nullable: true),
                LeaseUntil = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                Attempts = table.Column<int>(type: "integer", nullable: false),
                NextAttemptAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                PublishedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                FailedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                LastFailure = table.Column<string>(type: "character varying(48)", maxLength: 48, nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_outbox", x => x.Id);
            });

        migrationBuilder.CreateIndex(
            name: "IX_inbox_OrderId_ProcessedAt",
            table: "inbox",
            columns: ["OrderId", "ProcessedAt"]);

        migrationBuilder.CreateIndex(
            name: "ix_outbox_pending",
            table: "outbox",
            columns: ["NextAttemptAt", "OccurredAt"],
            filter: " \"PublishedAt\" IS NULL AND \"FailedAt\" IS NULL ");
        migrationBuilder.Sql("""
            REVOKE ALL ON TABLE public.outbox, public.inbox, public.inbox_retries FROM inventory_runtime;
            GRANT SELECT, INSERT ON TABLE public.outbox, public.inbox TO inventory_runtime;
            GRANT UPDATE ("LeaseId", "LeaseUntil", "Attempts", "NextAttemptAt", "PublishedAt", "FailedAt", "LastFailure")
                ON TABLE public.outbox TO inventory_runtime;
            GRANT SELECT, INSERT, DELETE ON TABLE public.inbox_retries TO inventory_runtime;
            GRANT UPDATE ("NextAttemptAt") ON TABLE public.inbox_retries TO inventory_runtime;
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "inbox");

        migrationBuilder.DropTable(
            name: "inbox_retries");

        migrationBuilder.DropTable(
            name: "outbox");
    }
}
