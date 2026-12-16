using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Mawi.Market.Modules.Ordering.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddReturnsAndMetrics : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "return_requests",
                schema: "ordering",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    seller_id = table.Column<Guid>(type: "uuid", nullable: false),
                    order_id = table.Column<Guid>(type: "uuid", nullable: false),
                    checkout_id = table.Column<Guid>(type: "uuid", nullable: true),
                    customer_id = table.Column<Guid>(type: "uuid", nullable: false),
                    order_number = table.Column<int>(type: "integer", nullable: false),
                    seller_name = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    reason = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    logistics_mode = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    description = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    reverse_instructions = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    seller_decision_reason = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    items = table.Column<string>(type: "jsonb", nullable: false),
                    photos = table.Column<string>(type: "jsonb", nullable: false),
                    refund_amount_cents = table.Column<long>(type: "bigint", nullable: false),
                    restocked = table.Column<bool>(type: "boolean", nullable: false),
                    requested_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    approved_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    store_review_deadline = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    store_confirm_deadline = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    returned_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    resolved_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_return_requests", x => x.id);
                });

            migrationBuilder.CreateIndex(
                name: "ix_return_requests_customer_id_requested_at",
                schema: "ordering",
                table: "return_requests",
                columns: new[] { "customer_id", "requested_at" });

            migrationBuilder.CreateIndex(
                name: "ix_return_requests_order_id",
                schema: "ordering",
                table: "return_requests",
                column: "order_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_return_requests_seller_id",
                schema: "ordering",
                table: "return_requests",
                column: "seller_id");

            migrationBuilder.CreateIndex(
                name: "ix_return_requests_seller_id_status_requested_at",
                schema: "ordering",
                table: "return_requests",
                columns: new[] { "seller_id", "status", "requested_at" });

            migrationBuilder.CreateIndex(
                name: "ix_return_requests_status_store_confirm_deadline",
                schema: "ordering",
                table: "return_requests",
                columns: new[] { "status", "store_confirm_deadline" });

            migrationBuilder.CreateIndex(
                name: "ix_return_requests_status_store_review_deadline",
                schema: "ordering",
                table: "return_requests",
                columns: new[] { "status", "store_review_deadline" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "return_requests",
                schema: "ordering");
        }
    }
}
