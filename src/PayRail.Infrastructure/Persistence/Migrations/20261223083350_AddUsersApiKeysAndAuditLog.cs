using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PayRail.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class _20261223083350_AddUsersApiKeysAndAuditLog : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "audit_log",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                actor_id = table.Column<Guid>(type: "uuid", nullable: true),
                actor_name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                action = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                target_type = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                target_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                before = table.Column<string>(type: "jsonb", nullable: true),
                after = table.Column<string>(type: "jsonb", nullable: true),
                ip_address = table.Column<string>(type: "character varying(45)", maxLength: 45, nullable: true),
                occurred_on_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_audit_log", x => x.id);
            })
            .Annotation("PayRail:AppendOnly", true)
            .Annotation("PayRail:RowLevelSecurity", "tenant_id");

        migrationBuilder.CreateTable(
            name: "users",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                email = table.Column<string>(type: "character varying(254)", maxLength: 254, nullable: true),
                display_name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                password_hash = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                is_service_account = table.Column<bool>(type: "boolean", nullable: false),
                roles = table.Column<string[]>(type: "text[]", nullable: false),
                active = table.Column<bool>(type: "boolean", nullable: false),
                failed_sign_in_count = table.Column<int>(type: "integer", nullable: false),
                locked_until_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                last_sign_in_on_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                created_on_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_users", x => x.id);
            })
            .Annotation("PayRail:RowLevelSecurity", "tenant_id");

        migrationBuilder.CreateTable(
            name: "api_keys",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                user_id = table.Column<Guid>(type: "uuid", nullable: false),
                name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                key_prefix = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                key_sha256 = table.Column<string>(type: "character(64)", fixedLength: true, maxLength: 64, nullable: false),
                created_by_user_id = table.Column<Guid>(type: "uuid", nullable: true),
                created_on_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                revoked_on_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_api_keys", x => x.id);
                table.ForeignKey(
                    name: "fk_api_keys_users_user_id",
                    column: x => x.user_id,
                    principalTable: "users",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
            })
            .Annotation("PayRail:RowLevelSecurity", "tenant_id");

        migrationBuilder.CreateIndex(
            name: "ix_api_keys_key_sha256",
            table: "api_keys",
            column: "key_sha256",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ix_api_keys_tenant_id_created_on_utc",
            table: "api_keys",
            columns: new[] { "tenant_id", "created_on_utc" });

        migrationBuilder.CreateIndex(
            name: "ix_api_keys_user_id",
            table: "api_keys",
            column: "user_id");

        migrationBuilder.CreateIndex(
            name: "ix_audit_log_tenant_id_occurred_on_utc",
            table: "audit_log",
            columns: new[] { "tenant_id", "occurred_on_utc" });

        migrationBuilder.CreateIndex(
            name: "ix_audit_log_tenant_id_target_type_target_id",
            table: "audit_log",
            columns: new[] { "tenant_id", "target_type", "target_id" });

        migrationBuilder.CreateIndex(
            name: "ix_users_email",
            table: "users",
            column: "email",
            unique: true,
            filter: "email IS NOT NULL");

        migrationBuilder.CreateIndex(
            name: "ix_users_tenant_id_display_name",
            table: "users",
            columns: new[] { "tenant_id", "display_name" });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "api_keys");

        migrationBuilder.DropTable(
            name: "audit_log");

        migrationBuilder.DropTable(
            name: "users");
    }
}
