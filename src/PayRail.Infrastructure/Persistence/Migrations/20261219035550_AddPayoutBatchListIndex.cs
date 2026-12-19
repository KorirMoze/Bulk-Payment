using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PayRail.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class _20261219035550_AddPayoutBatchListIndex : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateIndex(
            name: "ix_payout_batches_tenant_id_created_on_utc_id",
            table: "payout_batches",
            columns: new[] { "tenant_id", "created_on_utc", "id" });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "ix_payout_batches_tenant_id_created_on_utc_id",
            table: "payout_batches");
    }
}
