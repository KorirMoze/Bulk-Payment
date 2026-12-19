using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PayRail.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class _20261219025550_AddPayoutBatchStatusChanges : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "payout_batch_status_changes",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                batch_id = table.Column<Guid>(type: "uuid", nullable: false),
                from_status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                to_status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                reason = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: true),
                correlation_id = table.Column<Guid>(type: "uuid", nullable: false),
                occurred_on_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_payout_batch_status_changes", x => x.id);
                table.ForeignKey(
                    name: "fk_payout_batch_status_changes_payout_batches_batch_id",
                    column: x => x.batch_id,
                    principalTable: "payout_batches",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
            })
            .Annotation("PayRail:AppendOnly", true)
            .Annotation("PayRail:RowLevelSecurity", "tenant_id");

        migrationBuilder.CreateIndex(
            name: "ix_payout_batch_status_changes_batch_id",
            table: "payout_batch_status_changes",
            column: "batch_id");

        migrationBuilder.CreateIndex(
            name: "ix_payout_batch_status_changes_tenant_id_batch_id_occurred_on_",
            table: "payout_batch_status_changes",
            columns: new[] { "tenant_id", "batch_id", "occurred_on_utc" });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "payout_batch_status_changes");
    }
}
