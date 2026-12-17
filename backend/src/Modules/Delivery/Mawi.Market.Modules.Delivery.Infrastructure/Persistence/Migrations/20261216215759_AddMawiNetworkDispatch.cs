using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Mawi.Market.Modules.Delivery.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddMawiNetworkDispatch : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<long>(
                name: "courier_payout_cents",
                schema: "delivery",
                table: "deliveries",
                type: "bigint",
                nullable: false,
                defaultValue: 0L);

            migrationBuilder.AddColumn<long>(
                name: "delivery_fee_cents",
                schema: "delivery",
                table: "deliveries",
                type: "bigint",
                nullable: false,
                defaultValue: 0L);

            migrationBuilder.AddColumn<string>(
                name: "destination_city",
                schema: "delivery",
                table: "deliveries",
                type: "character varying(120)",
                maxLength: 120,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "destination_district",
                schema: "delivery",
                table: "deliveries",
                type: "character varying(120)",
                maxLength: 120,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "destination_state",
                schema: "delivery",
                table: "deliveries",
                type: "character varying(4)",
                maxLength: 4,
                nullable: true);

            migrationBuilder.AddColumn<double>(
                name: "estimated_distance_km",
                schema: "delivery",
                table: "deliveries",
                type: "double precision",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "mode",
                schema: "delivery",
                table: "deliveries",
                type: "character varying(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "OwnStore");

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "picked_up_at",
                schema: "delivery",
                table: "deliveries",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "pickup_address",
                schema: "delivery",
                table: "deliveries",
                type: "character varying(240)",
                maxLength: 240,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "pickup_store_name",
                schema: "delivery",
                table: "deliveries",
                type: "character varying(160)",
                maxLength: 160,
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "platform_margin_cents",
                schema: "delivery",
                table: "deliveries",
                type: "bigint",
                nullable: false,
                defaultValue: 0L);

            migrationBuilder.AddColumn<string>(
                name: "support_contact_note",
                schema: "delivery",
                table: "deliveries",
                type: "character varying(300)",
                maxLength: 300,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "city_network_tariffs",
                schema: "delivery",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    city = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    state = table.Column<string>(type: "character varying(4)", maxLength: 4, nullable: false),
                    base_fee_cents = table.Column<long>(type: "bigint", nullable: false),
                    per_km_cents = table.Column<long>(type: "bigint", nullable: false),
                    large_volume_surcharge_cents = table.Column<long>(type: "bigint", nullable: false),
                    courier_share_bps = table.Column<int>(type: "integer", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_city_network_tariffs", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "dispatch_jobs",
                schema: "delivery",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    seller_id = table.Column<Guid>(type: "uuid", nullable: false),
                    order_id = table.Column<Guid>(type: "uuid", nullable: false),
                    order_number = table.Column<int>(type: "integer", nullable: false),
                    city = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    state = table.Column<string>(type: "character varying(4)", maxLength: 4, nullable: false),
                    pickup_store_name = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    pickup_address = table.Column<string>(type: "character varying(240)", maxLength: 240, nullable: false),
                    pickup_latitude = table.Column<double>(type: "double precision", nullable: false),
                    pickup_longitude = table.Column<double>(type: "double precision", nullable: false),
                    destination_district = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    destination_latitude = table.Column<double>(type: "double precision", nullable: false),
                    destination_longitude = table.Column<double>(type: "double precision", nullable: false),
                    estimated_distance_km = table.Column<double>(type: "double precision", nullable: false),
                    delivery_fee_cents = table.Column<long>(type: "bigint", nullable: false),
                    courier_payout_cents = table.Column<long>(type: "bigint", nullable: false),
                    platform_margin_cents = table.Column<long>(type: "bigint", nullable: false),
                    requires_large_vehicle = table.Column<bool>(type: "boolean", nullable: false),
                    status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    assigned_courier_account_id = table.Column<Guid>(type: "uuid", nullable: true),
                    assigned_delivery_id = table.Column<Guid>(type: "uuid", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    timeout_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_at1 = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at1 = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_dispatch_jobs", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "dispatch_offers",
                schema: "delivery",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    dispatch_job_id = table.Column<Guid>(type: "uuid", nullable: false),
                    courier_account_id = table.Column<Guid>(type: "uuid", nullable: false),
                    score = table.Column<double>(type: "double precision", nullable: false),
                    distance_to_pickup_km = table.Column<double>(type: "double precision", nullable: false),
                    courier_payout_cents = table.Column<long>(type: "bigint", nullable: false),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    offered_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    expires_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    responded_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_dispatch_offers", x => x.id);
                    table.ForeignKey(
                        name: "fk_dispatch_offers_dispatch_jobs_dispatch_job_id",
                        column: x => x.dispatch_job_id,
                        principalSchema: "delivery",
                        principalTable: "dispatch_jobs",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_city_network_tariffs_city_state",
                schema: "delivery",
                table: "city_network_tariffs",
                columns: new[] { "city", "state" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_dispatch_jobs_order_id",
                schema: "delivery",
                table: "dispatch_jobs",
                column: "order_id");

            migrationBuilder.CreateIndex(
                name: "ix_dispatch_jobs_seller_id",
                schema: "delivery",
                table: "dispatch_jobs",
                column: "seller_id");

            migrationBuilder.CreateIndex(
                name: "ix_dispatch_jobs_status_timeout_at",
                schema: "delivery",
                table: "dispatch_jobs",
                columns: new[] { "status", "timeout_at" });

            migrationBuilder.CreateIndex(
                name: "ix_dispatch_offers_courier_account_id_status",
                schema: "delivery",
                table: "dispatch_offers",
                columns: new[] { "courier_account_id", "status" });

            migrationBuilder.CreateIndex(
                name: "ix_dispatch_offers_dispatch_job_id_status",
                schema: "delivery",
                table: "dispatch_offers",
                columns: new[] { "dispatch_job_id", "status" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "city_network_tariffs",
                schema: "delivery");

            migrationBuilder.DropTable(
                name: "dispatch_offers",
                schema: "delivery");

            migrationBuilder.DropTable(
                name: "dispatch_jobs",
                schema: "delivery");

            migrationBuilder.DropColumn(
                name: "courier_payout_cents",
                schema: "delivery",
                table: "deliveries");

            migrationBuilder.DropColumn(
                name: "delivery_fee_cents",
                schema: "delivery",
                table: "deliveries");

            migrationBuilder.DropColumn(
                name: "destination_city",
                schema: "delivery",
                table: "deliveries");

            migrationBuilder.DropColumn(
                name: "destination_district",
                schema: "delivery",
                table: "deliveries");

            migrationBuilder.DropColumn(
                name: "destination_state",
                schema: "delivery",
                table: "deliveries");

            migrationBuilder.DropColumn(
                name: "estimated_distance_km",
                schema: "delivery",
                table: "deliveries");

            migrationBuilder.DropColumn(
                name: "mode",
                schema: "delivery",
                table: "deliveries");

            migrationBuilder.DropColumn(
                name: "picked_up_at",
                schema: "delivery",
                table: "deliveries");

            migrationBuilder.DropColumn(
                name: "pickup_address",
                schema: "delivery",
                table: "deliveries");

            migrationBuilder.DropColumn(
                name: "pickup_store_name",
                schema: "delivery",
                table: "deliveries");

            migrationBuilder.DropColumn(
                name: "platform_margin_cents",
                schema: "delivery",
                table: "deliveries");

            migrationBuilder.DropColumn(
                name: "support_contact_note",
                schema: "delivery",
                table: "deliveries");
        }
    }
}
