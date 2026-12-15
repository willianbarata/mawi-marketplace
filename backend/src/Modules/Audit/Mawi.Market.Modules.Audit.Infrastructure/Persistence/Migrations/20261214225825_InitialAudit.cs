using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Mawi.Market.Modules.Audit.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class InitialAudit : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "audit");

            migrationBuilder.AlterDatabase()
                .Annotation("Npgsql:PostgresExtension:postgis", ",,");

            // Particionada por mês (RN-AUD-01): expirar = derrubar partição. A rotina diária cria as partições à frente;
            // a partição padrão recebe o que chegar antes disso.
            migrationBuilder.Sql("""
                CREATE TABLE audit.access_logs (
                    id uuid NOT NULL,
                    occurred_at timestamp with time zone NOT NULL,
                    account_id uuid NOT NULL,
                    ip_address character varying(45),
                    port integer,
                    device_id character varying(100),
                    user_agent character varying(300),
                    action character varying(300) NOT NULL,
                    CONSTRAINT pk_access_logs PRIMARY KEY (id, occurred_at)
                ) PARTITION BY RANGE (occurred_at);
                CREATE TABLE audit.access_logs_default PARTITION OF audit.access_logs DEFAULT;
                """);

            migrationBuilder.CreateTable(
                name: "audit_entries",
                schema: "audit",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    seller_id = table.Column<Guid>(type: "uuid", nullable: true),
                    actor_id = table.Column<Guid>(type: "uuid", nullable: true),
                    entity_type = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    entity_id = table.Column<Guid>(type: "uuid", nullable: false),
                    action = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    before = table.Column<string>(type: "jsonb", nullable: true),
                    after = table.Column<string>(type: "jsonb", nullable: true),
                    occurred_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_audit_entries", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "outbox_consumers",
                schema: "audit",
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
                schema: "audit",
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
                name: "ix_access_logs_account_id_occurred_at",
                schema: "audit",
                table: "access_logs",
                columns: new[] { "account_id", "occurred_at" });

            migrationBuilder.CreateIndex(
                name: "ix_audit_entries_entity_id_occurred_at",
                schema: "audit",
                table: "audit_entries",
                columns: new[] { "entity_id", "occurred_at" });

            migrationBuilder.CreateIndex(
                name: "ix_audit_entries_seller_id_occurred_at",
                schema: "audit",
                table: "audit_entries",
                columns: new[] { "seller_id", "occurred_at" });

            migrationBuilder.CreateIndex(
                name: "ix_outbox_messages_processed_at_next_attempt_at",
                schema: "audit",
                table: "outbox_messages",
                columns: new[] { "processed_at", "next_attempt_at" });

            // Imutabilidade no banco (RN-AUD-03): só a rotina de expiração apaga registros de acesso.
            migrationBuilder.Sql("""
                CREATE FUNCTION audit.reject_change() RETURNS trigger LANGUAGE plpgsql AS $$
                BEGIN
                    IF TG_OP = 'DELETE' AND TG_TABLE_NAME LIKE 'access_logs%' AND current_setting('mawi.audit_expiring', true) = 'on' THEN
                        RETURN OLD;
                    END IF;
                    RAISE EXCEPTION 'Registros de auditoria são imutáveis (RN-AUD-03): % em %', TG_OP, TG_TABLE_NAME;
                END $$;
                CREATE TRIGGER access_logs_immutable BEFORE UPDATE OR DELETE ON audit.access_logs FOR EACH ROW EXECUTE FUNCTION audit.reject_change();
                CREATE TRIGGER audit_entries_immutable BEFORE UPDATE OR DELETE ON audit.audit_entries FOR EACH ROW EXECUTE FUNCTION audit.reject_change();
                CREATE TRIGGER audit_entries_no_truncate BEFORE TRUNCATE ON audit.audit_entries FOR EACH STATEMENT EXECUTE FUNCTION audit.reject_change();
                CREATE TRIGGER access_logs_no_truncate BEFORE TRUNCATE ON audit.access_logs FOR EACH STATEMENT EXECUTE FUNCTION audit.reject_change();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS audit_entries_immutable ON audit.audit_entries; DROP TRIGGER IF EXISTS audit_entries_no_truncate ON audit.audit_entries;");
            migrationBuilder.Sql("DROP TABLE audit.access_logs CASCADE; DROP FUNCTION audit.reject_change();");

            migrationBuilder.DropTable(
                name: "audit_entries",
                schema: "audit");

            migrationBuilder.DropTable(
                name: "outbox_consumers",
                schema: "audit");

            migrationBuilder.DropTable(
                name: "outbox_messages",
                schema: "audit");
        }
    }
}
