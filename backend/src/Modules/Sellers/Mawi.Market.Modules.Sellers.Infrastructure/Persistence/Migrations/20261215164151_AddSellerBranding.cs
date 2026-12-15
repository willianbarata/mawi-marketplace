using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Mawi.Market.Modules.Sellers.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddSellerBranding : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "cover_key",
                schema: "sellers",
                table: "sellers",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "cover_thumb_key",
                schema: "sellers",
                table: "sellers",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "logo_key",
                schema: "sellers",
                table: "sellers",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "logo_thumb_key",
                schema: "sellers",
                table: "sellers",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "cover_key",
                schema: "sellers",
                table: "sellers");

            migrationBuilder.DropColumn(
                name: "cover_thumb_key",
                schema: "sellers",
                table: "sellers");

            migrationBuilder.DropColumn(
                name: "logo_key",
                schema: "sellers",
                table: "sellers");

            migrationBuilder.DropColumn(
                name: "logo_thumb_key",
                schema: "sellers",
                table: "sellers");
        }
    }
}
