using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PayRail.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class _20261215072014_AddBatchCorrelationId : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<Guid>(
            name: "correlation_id",
            table: "payout_batches",
            type: "uuid",
            nullable: false,
            defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "correlation_id",
            table: "payout_batches");
    }
}
