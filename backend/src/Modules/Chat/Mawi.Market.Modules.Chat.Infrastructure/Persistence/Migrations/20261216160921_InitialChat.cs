using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Mawi.Market.Modules.Chat.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class InitialChat : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "chat");

            migrationBuilder.AlterDatabase()
                .Annotation("Npgsql:PostgresExtension:postgis", ",,");

            migrationBuilder.CreateTable(
                name: "conversations",
                schema: "chat",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    listing_id = table.Column<Guid>(type: "uuid", nullable: false),
                    listing_title = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    listing_slug = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    buyer_account_id = table.Column<Guid>(type: "uuid", nullable: false),
                    seller_account_id = table.Column<Guid>(type: "uuid", nullable: false),
                    blocked_by_account_id = table.Column<Guid>(type: "uuid", nullable: true),
                    buyer_deleted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    seller_deleted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    buyer_last_read_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    seller_last_read_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    last_message_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_at1 = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_conversations", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "messages",
                schema: "chat",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    conversation_id = table.Column<Guid>(type: "uuid", nullable: false),
                    sender_account_id = table.Column<Guid>(type: "uuid", nullable: false),
                    kind = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    body = table.Column<string>(type: "character varying(1500)", maxLength: 1500, nullable: true),
                    photo_key = table.Column<string>(type: "character varying(260)", maxLength: 260, nullable: true),
                    photo_content_type = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    location_label = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: true),
                    approx_latitude = table.Column<double>(type: "double precision", nullable: true),
                    approx_longitude = table.Column<double>(type: "double precision", nullable: true),
                    offer_price_cents = table.Column<long>(type: "bigint", nullable: true),
                    offer_status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    safety_alerts_json = table.Column<string>(type: "jsonb", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_messages", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "outbox_consumers",
                schema: "chat",
                columns: table => new
                {
                    message_id = table.Column<Guid>(type: "uuid", nullable: false),
                    handler = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    processed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_outbox_consumers", x => new { x.message_id, x.handler });
                });

            migrationBuilder.CreateTable(
                name: "outbox_messages",
                schema: "chat",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    seller_id = table.Column<Guid>(type: "uuid", nullable: true),
                    type = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    payload = table.Column<string>(type: "jsonb", nullable: false),
                    occurred_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    processed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    attempts = table.Column<int>(type: "integer", nullable: false),
                    last_error = table.Column<string>(type: "text", nullable: true),
                    next_attempt_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_outbox_messages", x => x.id);
                });

            migrationBuilder.CreateIndex(
                name: "ix_conversations_buyer_account_id_last_message_at",
                schema: "chat",
                table: "conversations",
                columns: new[] { "buyer_account_id", "last_message_at" });

            migrationBuilder.CreateIndex(
                name: "ix_conversations_listing_id_buyer_account_id",
                schema: "chat",
                table: "conversations",
                columns: new[] { "listing_id", "buyer_account_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_conversations_seller_account_id_last_message_at",
                schema: "chat",
                table: "conversations",
                columns: new[] { "seller_account_id", "last_message_at" });

            migrationBuilder.CreateIndex(
                name: "ix_messages_conversation_id_created_at",
                schema: "chat",
                table: "messages",
                columns: new[] { "conversation_id", "created_at" });

            migrationBuilder.CreateIndex(
                name: "ix_outbox_messages_processed_at_next_attempt_at",
                schema: "chat",
                table: "outbox_messages",
                columns: new[] { "processed_at", "next_attempt_at" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "conversations",
                schema: "chat");

            migrationBuilder.DropTable(
                name: "messages",
                schema: "chat");

            migrationBuilder.DropTable(
                name: "outbox_consumers",
                schema: "chat");

            migrationBuilder.DropTable(
                name: "outbox_messages",
                schema: "chat");
        }
    }
}
