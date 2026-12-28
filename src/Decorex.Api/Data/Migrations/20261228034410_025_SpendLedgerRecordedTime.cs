using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Decorex.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class _025_SpendLedgerRecordedTime : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "RecordedAtUtc",
                table: "SpendLedgerEntries",
                type: "timestamp with time zone",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "RecordedAtUtc",
                table: "SpendLedgerEntries");
        }
    }
}
