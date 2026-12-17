using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Mawi.Market.Modules.Couriers.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddCourierWalletAndPayouts : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ledger_entries",
                schema: "couriers",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    courier_profile_id = table.Column<Guid>(type: "uuid", nullable: false),
                    account_id = table.Column<Guid>(type: "uuid", nullable: false),
                    kind = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    amount_cents = table.Column<long>(type: "bigint", nullable: false),
                    reference_key = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    description = table.Column<string>(type: "character varying(260)", maxLength: 260, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_ledger_entries", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "payouts",
                schema: "couriers",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    courier_profile_id = table.Column<Guid>(type: "uuid", nullable: false),
                    account_id = table.Column<Guid>(type: "uuid", nullable: false),
                    amount_cents = table.Column<long>(type: "bigint", nullable: false),
                    pix_key = table.Column<string>(type: "character varying(11)", maxLength: 11, nullable: false),
                    idempotency_key = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    external_ref = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: true),
                    failure_reason = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    completed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_payouts", x => x.id);
                });

            migrationBuilder.CreateIndex(
                name: "ix_ledger_entries_courier_profile_id_created_at",
                schema: "couriers",
                table: "ledger_entries",
                columns: new[] { "courier_profile_id", "created_at" });

            migrationBuilder.CreateIndex(
                name: "ix_ledger_entries_reference_key",
                schema: "couriers",
                table: "ledger_entries",
                column: "reference_key",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_payouts_courier_profile_id_created_at",
                schema: "couriers",
                table: "payouts",
                columns: new[] { "courier_profile_id", "created_at" });

            migrationBuilder.CreateIndex(
                name: "ix_payouts_courier_profile_id_idempotency_key",
                schema: "couriers",
                table: "payouts",
                columns: new[] { "courier_profile_id", "idempotency_key" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ledger_entries",
                schema: "couriers");

            migrationBuilder.DropTable(
                name: "payouts",
                schema: "couriers");
        }
    }
}
