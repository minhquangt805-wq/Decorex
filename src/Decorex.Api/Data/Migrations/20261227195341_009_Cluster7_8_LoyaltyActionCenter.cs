using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Decorex.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class _009_Cluster7_8_LoyaltyActionCenter : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "BodyText",
                table: "OutboxMessages",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "DeadLettered",
                table: "OutboxMessages",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "DedupeKey",
                table: "OutboxMessages",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "LastError",
                table: "OutboxMessages",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "RecipientEmail",
                table: "OutboxMessages",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "RecipientUserId",
                table: "OutboxMessages",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Subject",
                table: "OutboxMessages",
                type: "text",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "LeaderboardPeriodSnapshots",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    PeriodType = table.Column<int>(type: "integer", nullable: false),
                    PeriodKey = table.Column<string>(type: "text", nullable: false),
                    CustomerId = table.Column<string>(type: "text", nullable: false),
                    RankPosition = table.Column<int>(type: "integer", nullable: false),
                    ClampedSpendVnd = table.Column<long>(type: "bigint", nullable: false),
                    AttainedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    IsFinalized = table.Column<bool>(type: "boolean", nullable: false),
                    FinalizedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LeaderboardPeriodSnapshots", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "LeaderboardRewardGrants",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    PeriodType = table.Column<int>(type: "integer", nullable: false),
                    PeriodKey = table.Column<string>(type: "text", nullable: false),
                    RankPosition = table.Column<int>(type: "integer", nullable: false),
                    CustomerId = table.Column<string>(type: "text", nullable: false),
                    VoucherId = table.Column<Guid>(type: "uuid", nullable: false),
                    GrantedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LeaderboardRewardGrants", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "LeaderboardRewardRules",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    PeriodType = table.Column<int>(type: "integer", nullable: false),
                    RankPosition = table.Column<int>(type: "integer", nullable: false),
                    DiscountType = table.Column<int>(type: "integer", nullable: false),
                    DiscountValue = table.Column<long>(type: "bigint", nullable: false),
                    MaxDiscountVnd = table.Column<long>(type: "bigint", nullable: true),
                    MinOrderSubtotalVnd = table.Column<long>(type: "bigint", nullable: false),
                    ValidDays = table.Column<int>(type: "integer", nullable: false),
                    IsActive = table.Column<bool>(type: "boolean", nullable: false),
                    UpdatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LeaderboardRewardRules", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "SpendLedgerEntries",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    CustomerId = table.Column<string>(type: "text", nullable: false),
                    OrderId = table.Column<Guid>(type: "uuid", nullable: true),
                    RefundRecordId = table.Column<Guid>(type: "uuid", nullable: true),
                    SignedAmountVnd = table.Column<long>(type: "bigint", nullable: false),
                    PeriodWeekKey = table.Column<string>(type: "text", nullable: false),
                    PeriodMonthKey = table.Column<string>(type: "text", nullable: false),
                    Reason = table.Column<string>(type: "text", nullable: false),
                    IdempotencyKey = table.Column<string>(type: "text", nullable: false),
                    OccurredAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SpendLedgerEntries", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_OutboxMessages_DedupeKey",
                table: "OutboxMessages",
                column: "DedupeKey",
                unique: true,
                filter: "\"DedupeKey\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_LeaderboardPeriodSnapshots_PeriodType_PeriodKey_CustomerId",
                table: "LeaderboardPeriodSnapshots",
                columns: new[] { "PeriodType", "PeriodKey", "CustomerId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_LeaderboardRewardGrants_PeriodType_PeriodKey_RankPosition",
                table: "LeaderboardRewardGrants",
                columns: new[] { "PeriodType", "PeriodKey", "RankPosition" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_LeaderboardRewardRules_PeriodType_RankPosition",
                table: "LeaderboardRewardRules",
                columns: new[] { "PeriodType", "RankPosition" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_SpendLedgerEntries_CustomerId_PeriodMonthKey",
                table: "SpendLedgerEntries",
                columns: new[] { "CustomerId", "PeriodMonthKey" });

            migrationBuilder.CreateIndex(
                name: "IX_SpendLedgerEntries_CustomerId_PeriodWeekKey",
                table: "SpendLedgerEntries",
                columns: new[] { "CustomerId", "PeriodWeekKey" });

            migrationBuilder.CreateIndex(
                name: "IX_SpendLedgerEntries_IdempotencyKey",
                table: "SpendLedgerEntries",
                column: "IdempotencyKey",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "LeaderboardPeriodSnapshots");

            migrationBuilder.DropTable(
                name: "LeaderboardRewardGrants");

            migrationBuilder.DropTable(
                name: "LeaderboardRewardRules");

            migrationBuilder.DropTable(
                name: "SpendLedgerEntries");

            migrationBuilder.DropIndex(
                name: "IX_OutboxMessages_DedupeKey",
                table: "OutboxMessages");

            migrationBuilder.DropColumn(
                name: "BodyText",
                table: "OutboxMessages");

            migrationBuilder.DropColumn(
                name: "DeadLettered",
                table: "OutboxMessages");

            migrationBuilder.DropColumn(
                name: "DedupeKey",
                table: "OutboxMessages");

            migrationBuilder.DropColumn(
                name: "LastError",
                table: "OutboxMessages");

            migrationBuilder.DropColumn(
                name: "RecipientEmail",
                table: "OutboxMessages");

            migrationBuilder.DropColumn(
                name: "RecipientUserId",
                table: "OutboxMessages");

            migrationBuilder.DropColumn(
                name: "Subject",
                table: "OutboxMessages");
        }
    }
}
