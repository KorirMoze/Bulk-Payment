using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PayRail.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class _20261215081754_InitialCreate : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "funding_accounts",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                currency = table.Column<string>(type: "character(3)", fixedLength: true, maxLength: 3, nullable: false),
                available_balance = table.Column<decimal>(type: "numeric(19,4)", nullable: false),
                reserved_balance = table.Column<decimal>(type: "numeric(19,4)", nullable: false),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_funding_accounts", x => x.id);
                table.CheckConstraint("ck_funding_accounts_balances_non_negative", "available_balance >= 0 AND reserved_balance >= 0");
            })
            .Annotation("PayRail:RowLevelSecurity", "tenant_id");

        migrationBuilder.CreateTable(
            name: "inbox_messages",
            columns: table => new
            {
                message_id = table.Column<Guid>(type: "uuid", nullable: false),
                consumer_name = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                tenant_id = table.Column<Guid>(type: "uuid", nullable: true),
                processed_on_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_inbox_messages", x => new { x.message_id, x.consumer_name });
            });

        migrationBuilder.CreateTable(
            name: "outbox_messages",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                tenant_id = table.Column<Guid>(type: "uuid", nullable: true),
                type = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                payload = table.Column<string>(type: "jsonb", nullable: false),
                correlation_id = table.Column<Guid>(type: "uuid", nullable: false),
                occurred_on_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                processed_on_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                retry_count = table.Column<int>(type: "integer", nullable: false),
                last_error = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_outbox_messages", x => x.id);
            });

        migrationBuilder.CreateTable(
            name: "ledger_entries",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                account_id = table.Column<Guid>(type: "uuid", nullable: false),
                payout_item_id = table.Column<Guid>(type: "uuid", nullable: false),
                entry_type = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                amount = table.Column<decimal>(type: "numeric(19,4)", nullable: false),
                currency = table.Column<string>(type: "character(3)", fixedLength: true, maxLength: 3, nullable: false),
                available_balance_after = table.Column<decimal>(type: "numeric(19,4)", nullable: false),
                reserved_balance_after = table.Column<decimal>(type: "numeric(19,4)", nullable: false),
                description = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                occurred_on_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_ledger_entries", x => x.id);
                table.ForeignKey(
                    name: "fk_ledger_entries_funding_accounts_account_id",
                    column: x => x.account_id,
                    principalTable: "funding_accounts",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
            })
            .Annotation("PayRail:AppendOnly", true)
            .Annotation("PayRail:RowLevelSecurity", "tenant_id");

        migrationBuilder.CreateTable(
            name: "payout_batches",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                source_account_id = table.Column<Guid>(type: "uuid", nullable: false),
                correlation_id = table.Column<Guid>(type: "uuid", nullable: false),
                file_name = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                storage_key = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: false),
                currency = table.Column<string>(type: "character(3)", fixedLength: true, maxLength: 3, nullable: false),
                chunk_size = table.Column<int>(type: "integer", nullable: false),
                status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                created_on_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                completed_on_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                expected_item_count = table.Column<int>(type: "integer", nullable: true),
                total_amount = table.Column<decimal>(type: "numeric(19,4)", nullable: true),
                succeeded_count = table.Column<int>(type: "integer", nullable: true),
                failed_count = table.Column<int>(type: "integer", nullable: true),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_payout_batches", x => x.id);
                table.ForeignKey(
                    name: "fk_payout_batches_funding_accounts_source_account_id",
                    column: x => x.source_account_id,
                    principalTable: "funding_accounts",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
            })
            .Annotation("PayRail:RowLevelSecurity", "tenant_id");

        migrationBuilder.CreateTable(
            name: "bulk_import_chunks",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                batch_id = table.Column<Guid>(type: "uuid", nullable: false),
                chunk_index = table.Column<int>(type: "integer", nullable: false),
                item_count = table.Column<int>(type: "integer", nullable: false),
                reserved_item_count = table.Column<int>(type: "integer", nullable: false),
                reserved_amount = table.Column<decimal>(type: "numeric(19,4)", nullable: false),
                processed_on_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_bulk_import_chunks", x => x.id);
                table.ForeignKey(
                    name: "fk_bulk_import_chunks_payout_batches_batch_id",
                    column: x => x.batch_id,
                    principalTable: "payout_batches",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
            })
            .Annotation("PayRail:RowLevelSecurity", "tenant_id");

        migrationBuilder.CreateTable(
            name: "payout_items",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                batch_id = table.Column<Guid>(type: "uuid", nullable: false),
                account_id = table.Column<Guid>(type: "uuid", nullable: false),
                line_number = table.Column<int>(type: "integer", nullable: false),
                recipient_identifier = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                external_reference = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                provider_reference = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                failure_code = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                failure_reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                created_on_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                updated_on_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                amount = table.Column<decimal>(type: "numeric(19,4)", nullable: false),
                currency = table.Column<string>(type: "character(3)", fixedLength: true, maxLength: 3, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_payout_items", x => x.id);
                table.ForeignKey(
                    name: "fk_payout_items_payout_batches_batch_id",
                    column: x => x.batch_id,
                    principalTable: "payout_batches",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
            })
            .Annotation("PayRail:RowLevelSecurity", "tenant_id");

        migrationBuilder.CreateIndex(
            name: "ix_bulk_import_chunks_batch_id",
            table: "bulk_import_chunks",
            column: "batch_id");

        migrationBuilder.CreateIndex(
            name: "ix_bulk_import_chunks_tenant_id_batch_id_chunk_index",
            table: "bulk_import_chunks",
            columns: new[] { "tenant_id", "batch_id", "chunk_index" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ix_funding_accounts_tenant_id",
            table: "funding_accounts",
            column: "tenant_id");

        migrationBuilder.CreateIndex(
            name: "ix_inbox_messages_tenant_id",
            table: "inbox_messages",
            column: "tenant_id");

        migrationBuilder.CreateIndex(
            name: "ix_ledger_entries_account_id",
            table: "ledger_entries",
            column: "account_id");

        migrationBuilder.CreateIndex(
            name: "ix_ledger_entries_payout_item_id",
            table: "ledger_entries",
            column: "payout_item_id");

        migrationBuilder.CreateIndex(
            name: "ix_ledger_entries_tenant_id_account_id_occurred_on_utc",
            table: "ledger_entries",
            columns: new[] { "tenant_id", "account_id", "occurred_on_utc" });

        migrationBuilder.CreateIndex(
            name: "ix_outbox_messages_tenant_id",
            table: "outbox_messages",
            column: "tenant_id");

        migrationBuilder.CreateIndex(
            name: "ix_outbox_messages_unprocessed",
            table: "outbox_messages",
            column: "occurred_on_utc",
            filter: "processed_on_utc IS NULL");

        migrationBuilder.CreateIndex(
            name: "ix_payout_batches_source_account_id",
            table: "payout_batches",
            column: "source_account_id");

        migrationBuilder.CreateIndex(
            name: "ix_payout_batches_status_created_on_utc",
            table: "payout_batches",
            columns: new[] { "status", "created_on_utc" });

        migrationBuilder.CreateIndex(
            name: "ix_payout_batches_tenant_id_source_account_id_created_on_utc",
            table: "payout_batches",
            columns: new[] { "tenant_id", "source_account_id", "created_on_utc" });

        migrationBuilder.CreateIndex(
            name: "ix_payout_items_batch_id_status",
            table: "payout_items",
            columns: new[] { "batch_id", "status" });

        migrationBuilder.CreateIndex(
            name: "ix_payout_items_status_updated_on_utc",
            table: "payout_items",
            columns: new[] { "status", "updated_on_utc" });

        migrationBuilder.CreateIndex(
            name: "ix_payout_items_tenant_id_batch_id_external_reference",
            table: "payout_items",
            columns: new[] { "tenant_id", "batch_id", "external_reference" },
            unique: true,
            filter: "external_reference IS NOT NULL");

        migrationBuilder.CreateIndex(
            name: "ix_payout_items_tenant_id_batch_id_line_number",
            table: "payout_items",
            columns: new[] { "tenant_id", "batch_id", "line_number" },
            unique: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "bulk_import_chunks");

        migrationBuilder.DropTable(
            name: "inbox_messages");

        migrationBuilder.DropTable(
            name: "ledger_entries");

        migrationBuilder.DropTable(
            name: "outbox_messages");

        migrationBuilder.DropTable(
            name: "payout_items");

        migrationBuilder.DropTable(
            name: "payout_batches");

        migrationBuilder.DropTable(
            name: "funding_accounts");
    }
}
