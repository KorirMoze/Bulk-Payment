using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PayRail.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Hand-written guards that EF Core cannot model:
    /// <list type="bullet">
    /// <item>Row-level security on every tenant-owned table, keyed by the <c>app.tenant_id</c> session setting
    /// (set per connection by <c>TenantSessionInterceptor</c>; <c>'*'</c> = trusted system scope). Superusers
    /// bypass RLS, so the application must connect as a non-superuser role (see docs/ARCHITECTURE.md).</item>
    /// <item>Append-only <c>ledger_entries</c>: a trigger rejects UPDATE, DELETE and TRUNCATE for every role.</item>
    /// </list>
    /// </summary>
    public partial class _20261215071550_RowLevelSecurityAndLedgerGuards : Migration
    {
        private static readonly string[] TenantTables =
        [
            "funding_accounts",
            "payout_batches",
            "payout_items",
            "bulk_import_chunks",
            "ledger_entries",
        ];

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            foreach (var table in TenantTables)
            {
                migrationBuilder.Sql($"""
                    ALTER TABLE {table} ENABLE ROW LEVEL SECURITY;
                    ALTER TABLE {table} FORCE ROW LEVEL SECURITY;
                    CREATE POLICY tenant_isolation ON {table}
                        USING (current_setting('app.tenant_id', true) IN ('*', tenant_id::text))
                        WITH CHECK (current_setting('app.tenant_id', true) IN ('*', tenant_id::text));
                    """);
            }

            migrationBuilder.Sql("""
                CREATE OR REPLACE FUNCTION payrail_reject_ledger_mutation() RETURNS trigger
                LANGUAGE plpgsql AS $$
                BEGIN
                    RAISE EXCEPTION 'ledger_entries is append-only: % is not allowed', TG_OP
                        USING ERRCODE = 'insufficient_privilege';
                END;
                $$;

                CREATE TRIGGER trg_ledger_entries_append_only
                    BEFORE UPDATE OR DELETE ON ledger_entries
                    FOR EACH ROW EXECUTE FUNCTION payrail_reject_ledger_mutation();

                CREATE TRIGGER trg_ledger_entries_no_truncate
                    BEFORE TRUNCATE ON ledger_entries
                    FOR EACH STATEMENT EXECUTE FUNCTION payrail_reject_ledger_mutation();
                """);

            // Grant the least-privilege application role, when it exists (created by ops / docker init script).
            migrationBuilder.Sql("""
                DO $$
                BEGIN
                    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'payrail_app') THEN
                        GRANT SELECT, INSERT, UPDATE ON funding_accounts, payout_batches, payout_items,
                            bulk_import_chunks, outbox_messages, inbox_messages TO payrail_app;
                        GRANT SELECT, INSERT ON ledger_entries TO payrail_app;
                        REVOKE UPDATE, DELETE, TRUNCATE ON ledger_entries FROM payrail_app;
                    END IF;
                END
                $$;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DROP TRIGGER IF EXISTS trg_ledger_entries_no_truncate ON ledger_entries;
                DROP TRIGGER IF EXISTS trg_ledger_entries_append_only ON ledger_entries;
                DROP FUNCTION IF EXISTS payrail_reject_ledger_mutation();
                """);

            foreach (var table in TenantTables)
            {
                migrationBuilder.Sql($"""
                    DROP POLICY IF EXISTS tenant_isolation ON {table};
                    ALTER TABLE {table} NO FORCE ROW LEVEL SECURITY;
                    ALTER TABLE {table} DISABLE ROW LEVEL SECURITY;
                    """);
            }
        }
    }
}
