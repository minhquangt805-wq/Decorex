using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Decorex.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class _002_BackendComplete : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "PreparationStatus",
                table: "OrderItems",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "LastReminderSentAtUtc",
                table: "CustomDesignRequests",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ReminderCount",
                table: "CustomDesignRequests",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<bool>(
                name: "CustomerAcceptedDelay",
                table: "AfterSalesCases",
                type: "boolean",
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "ProposedNewDeadline",
                table: "AfterSalesCases",
                type: "date",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "PreparationStatus",
                table: "OrderItems");

            migrationBuilder.DropColumn(
                name: "LastReminderSentAtUtc",
                table: "CustomDesignRequests");

            migrationBuilder.DropColumn(
                name: "ReminderCount",
                table: "CustomDesignRequests");

            migrationBuilder.DropColumn(
                name: "CustomerAcceptedDelay",
                table: "AfterSalesCases");

            migrationBuilder.DropColumn(
                name: "ProposedNewDeadline",
                table: "AfterSalesCases");
        }
    }
}
