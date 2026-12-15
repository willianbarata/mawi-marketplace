using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Mawi.Market.Modules.Sellers.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class StoreHours : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "manually_closed_at",
                schema: "sellers",
                table: "sellers",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "manually_closed_by",
                schema: "sellers",
                table: "sellers",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "opening_hours",
                schema: "sellers",
                table: "sellers",
                type: "jsonb",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "paused_by",
                schema: "sellers",
                table: "sellers",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "paused_until",
                schema: "sellers",
                table: "sellers",
                type: "timestamp with time zone",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "manually_closed_at",
                schema: "sellers",
                table: "sellers");

            migrationBuilder.DropColumn(
                name: "manually_closed_by",
                schema: "sellers",
                table: "sellers");

            migrationBuilder.DropColumn(
                name: "opening_hours",
                schema: "sellers",
                table: "sellers");

            migrationBuilder.DropColumn(
                name: "paused_by",
                schema: "sellers",
                table: "sellers");

            migrationBuilder.DropColumn(
                name: "paused_until",
                schema: "sellers",
                table: "sellers");
        }
    }
}
