using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Decorex.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class _012_P0_2_LeaderboardPeriodHeader : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "LeaderboardPeriodHeaders",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    PeriodType = table.Column<int>(type: "integer", nullable: false),
                    PeriodKey = table.Column<string>(type: "text", nullable: false),
                    IsFinalized = table.Column<bool>(type: "boolean", nullable: false),
                    RankedCustomersCount = table.Column<int>(type: "integer", nullable: false),
                    RewardsGrantedCount = table.Column<int>(type: "integer", nullable: false),
                    RuleVersionSnapshotJson = table.Column<string>(type: "text", nullable: false),
                    FinalizedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LeaderboardPeriodHeaders", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_LeaderboardPeriodHeaders_PeriodType_PeriodKey",
                table: "LeaderboardPeriodHeaders",
                columns: new[] { "PeriodType", "PeriodKey" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "LeaderboardPeriodHeaders");
        }
    }
}
