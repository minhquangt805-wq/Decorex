using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Decorex.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class _027_CloudflareFreeAiDurableBudget : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "CloudflareAiDailyBudgets",
                columns: table => new
                {
                    DayUtc = table.Column<DateOnly>(type: "date", nullable: false),
                    ChargedNeurons = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CloudflareAiDailyBudgets", x => x.DayUtc);
                });

            migrationBuilder.CreateTable(
                name: "CloudflareAiBudgetReservations",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    BudgetDayUtc = table.Column<DateOnly>(type: "date", nullable: false),
                    ReservedNeurons = table.Column<int>(type: "integer", nullable: false),
                    ActualNeurons = table.Column<int>(type: "integer", nullable: true),
                    ReservedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    SettledAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CloudflareAiBudgetReservations", x => x.Id);
                    table.ForeignKey(
                        name: "FK_CloudflareAiBudgetReservations_CloudflareAiDailyBudgets_Bud~",
                        column: x => x.BudgetDayUtc,
                        principalTable: "CloudflareAiDailyBudgets",
                        principalColumn: "DayUtc",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_CloudflareAiBudgetReservations_BudgetDayUtc",
                table: "CloudflareAiBudgetReservations",
                column: "BudgetDayUtc");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "CloudflareAiBudgetReservations");

            migrationBuilder.DropTable(
                name: "CloudflareAiDailyBudgets");
        }
    }
}
