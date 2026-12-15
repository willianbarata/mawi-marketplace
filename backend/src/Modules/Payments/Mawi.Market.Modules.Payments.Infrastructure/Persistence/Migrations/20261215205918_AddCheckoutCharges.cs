using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Mawi.Market.Modules.Payments.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddCheckoutCharges : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_payments_provider_payment_id",
                schema: "payments",
                table: "payments");

            migrationBuilder.AddColumn<Guid>(
                name: "checkout_id",
                schema: "payments",
                table: "payments",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "checkout_charges",
                schema: "payments",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    checkout_id = table.Column<Guid>(type: "uuid", nullable: false),
                    customer_id = table.Column<Guid>(type: "uuid", nullable: false),
                    method = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    total_amount_cents = table.Column<long>(type: "bigint", nullable: false),
                    refunded_cents = table.Column<long>(type: "bigint", nullable: false),
                    status = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    provider = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    provider_payment_id = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    pix_code = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    expires_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    confirmed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    failure_reason = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    created_at1 = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_checkout_charges", x => x.id);
                });

            migrationBuilder.CreateIndex(
                name: "ix_payments_checkout_id",
                schema: "payments",
                table: "payments",
                column: "checkout_id");

            migrationBuilder.CreateIndex(
                name: "ix_payments_provider_payment_id",
                schema: "payments",
                table: "payments",
                column: "provider_payment_id",
                unique: true,
                filter: "checkout_id IS NULL");

            migrationBuilder.CreateIndex(
                name: "ix_checkout_charges_checkout_id",
                schema: "payments",
                table: "checkout_charges",
                column: "checkout_id");

            migrationBuilder.CreateIndex(
                name: "ix_checkout_charges_provider_payment_id",
                schema: "payments",
                table: "checkout_charges",
                column: "provider_payment_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_checkout_charges_status_expires_at",
                schema: "payments",
                table: "checkout_charges",
                columns: new[] { "status", "expires_at" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "checkout_charges",
                schema: "payments");

            migrationBuilder.DropIndex(
                name: "ix_payments_checkout_id",
                schema: "payments",
                table: "payments");

            migrationBuilder.DropIndex(
                name: "ix_payments_provider_payment_id",
                schema: "payments",
                table: "payments");

            migrationBuilder.DropColumn(
                name: "checkout_id",
                schema: "payments",
                table: "payments");

            migrationBuilder.CreateIndex(
                name: "ix_payments_provider_payment_id",
                schema: "payments",
                table: "payments",
                column: "provider_payment_id",
                unique: true);
        }
    }
}
