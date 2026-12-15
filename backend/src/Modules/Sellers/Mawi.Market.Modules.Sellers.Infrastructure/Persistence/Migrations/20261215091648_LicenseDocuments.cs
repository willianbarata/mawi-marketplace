using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Mawi.Market.Modules.Sellers.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class LicenseDocuments : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "document_content_type",
                schema: "sellers",
                table: "licenses",
                type: "character varying(40)",
                maxLength: 40,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "document_key",
                schema: "sellers",
                table: "licenses",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "document_uploaded_at",
                schema: "sellers",
                table: "licenses",
                type: "timestamp with time zone",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "document_content_type",
                schema: "sellers",
                table: "licenses");

            migrationBuilder.DropColumn(
                name: "document_key",
                schema: "sellers",
                table: "licenses");

            migrationBuilder.DropColumn(
                name: "document_uploaded_at",
                schema: "sellers",
                table: "licenses");
        }
    }
}
