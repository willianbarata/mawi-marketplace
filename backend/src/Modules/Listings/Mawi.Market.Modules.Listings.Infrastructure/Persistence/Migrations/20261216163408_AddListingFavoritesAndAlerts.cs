using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Mawi.Market.Modules.Listings.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddListingFavoritesAndAlerts : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "favorites",
                schema: "listings",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    account_id = table.Column<Guid>(type: "uuid", nullable: false),
                    listing_id = table.Column<Guid>(type: "uuid", nullable: false),
                    last_notified_price_cents = table.Column<long>(type: "bigint", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_favorites", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "saved_search_alerts",
                schema: "listings",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    account_id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    query_text = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: true),
                    category_id = table.Column<Guid>(type: "uuid", nullable: true),
                    city = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: true),
                    state = table.Column<string>(type: "character varying(2)", maxLength: 2, nullable: true),
                    min_price_cents = table.Column<long>(type: "bigint", nullable: true),
                    max_price_cents = table.Column<long>(type: "bigint", nullable: true),
                    condition = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    active = table.Column<bool>(type: "boolean", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_saved_search_alerts", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "saved_search_matches",
                schema: "listings",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    alert_id = table.Column<Guid>(type: "uuid", nullable: false),
                    listing_id = table.Column<Guid>(type: "uuid", nullable: false),
                    notified_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_saved_search_matches", x => x.id);
                });

            migrationBuilder.CreateIndex(
                name: "ix_favorites_account_id_listing_id",
                schema: "listings",
                table: "favorites",
                columns: new[] { "account_id", "listing_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_favorites_listing_id",
                schema: "listings",
                table: "favorites",
                column: "listing_id");

            migrationBuilder.CreateIndex(
                name: "ix_saved_search_alerts_account_id_active",
                schema: "listings",
                table: "saved_search_alerts",
                columns: new[] { "account_id", "active" });

            migrationBuilder.CreateIndex(
                name: "ix_saved_search_matches_alert_id_listing_id",
                schema: "listings",
                table: "saved_search_matches",
                columns: new[] { "alert_id", "listing_id" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "favorites",
                schema: "listings");

            migrationBuilder.DropTable(
                name: "saved_search_alerts",
                schema: "listings");

            migrationBuilder.DropTable(
                name: "saved_search_matches",
                schema: "listings");
        }
    }
}
