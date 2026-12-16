using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DistributedSystemsLab.Payments.Persistence.Migrations;

/// <inheritdoc />
public partial class InitialPayments : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "payment_operations",
            columns: table => new
            {
                OperationId = table.Column<Guid>(type: "uuid", nullable: false),
                AmountMinor = table.Column<long>(type: "bigint", nullable: true),
                Currency = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: true),
                Simulation = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: true),
                State = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                RecordedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                ReversedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_payment_operations", x => x.OperationId);
                table.CheckConstraint("ck_payment_request", "(\"AmountMinor\" IS NULL AND \"Currency\" IS NULL AND \"Simulation\" IS NULL AND \"State\" = 'Reversed')\nOR (\"AmountMinor\" IS NOT NULL AND \"AmountMinor\" > 0 AND \"Currency\" IS NOT NULL AND \"Simulation\" IS NOT NULL)");
                table.CheckConstraint("ck_payment_reversal", "(\"State\" = 'Reversed') = (\"ReversedAt\" IS NOT NULL)");
            });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "payment_operations");
    }
}
