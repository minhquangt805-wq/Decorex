using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Decorex.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class _016_Wave3_DurableDispatchOutboxJobCursorAndIndexes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "ClientParcelReference",
                table: "Shipments",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "DispatchAttemptCount",
                table: "Shipments",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "DispatchInitiatedAtUtc",
                table: "Shipments",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "DispatchIntentState",
                table: "Shipments",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<string>(
                name: "LastExternalError",
                table: "Shipments",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Channel",
                table: "OutboxMessages",
                type: "text",
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "ClaimedByWorkerId",
                table: "OutboxMessages",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "FencingToken",
                table: "OutboxMessages",
                type: "bigint",
                nullable: false,
                defaultValue: 0L);

            migrationBuilder.AddColumn<bool>(
                name: "IsMarketing",
                table: "OutboxMessages",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "LeaseExpiresAtUtc",
                table: "OutboxMessages",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "NextAttemptAtUtc",
                table: "OutboxMessages",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "Status",
                table: "OutboxMessages",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.CreateTable(
                name: "ScheduledJobStates",
                columns: table => new
                {
                    JobKey = table.Column<string>(type: "text", nullable: false),
                    LastProcessedPeriodKey = table.Column<string>(type: "text", nullable: true),
                    LastSucceededAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    LastFailedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    LastError = table.Column<string>(type: "text", nullable: true),
                    LeaseOwner = table.Column<string>(type: "text", nullable: true),
                    LeaseExpiresAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    RunCount = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ScheduledJobStates", x => x.JobKey);
                });

            migrationBuilder.CreateIndex(
                name: "IX_UserSessions_UserId_IsRevoked",
                table: "UserSessions",
                columns: new[] { "UserId", "IsRevoked" });

            migrationBuilder.CreateIndex(
                name: "IX_StockReservations_IsCommitted_IsReleased_ExpiresAtUtc",
                table: "StockReservations",
                columns: new[] { "IsCommitted", "IsReleased", "ExpiresAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_Shipments_ClientParcelReference",
                table: "Shipments",
                column: "ClientParcelReference",
                unique: true,
                filter: "\"ClientParcelReference\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_OutboxMessages_Status_NextAttemptAtUtc_LeaseExpiresAtUtc",
                table: "OutboxMessages",
                columns: new[] { "Status", "NextAttemptAtUtc", "LeaseExpiresAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_CustomQuotes_CustomRequestId_VersionNumber",
                table: "CustomQuotes",
                columns: new[] { "CustomRequestId", "VersionNumber" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_CodRemittances_ShipmentId",
                table: "CodRemittances",
                column: "ShipmentId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_CodCollections_ShipmentId",
                table: "CodCollections",
                column: "ShipmentId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_AddressAmendmentRequests_OrderId_VersionNumber",
                table: "AddressAmendmentRequests",
                columns: new[] { "OrderId", "VersionNumber" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ScheduledJobStates");

            migrationBuilder.DropIndex(
                name: "IX_UserSessions_UserId_IsRevoked",
                table: "UserSessions");

            migrationBuilder.DropIndex(
                name: "IX_StockReservations_IsCommitted_IsReleased_ExpiresAtUtc",
                table: "StockReservations");

            migrationBuilder.DropIndex(
                name: "IX_Shipments_ClientParcelReference",
                table: "Shipments");

            migrationBuilder.DropIndex(
                name: "IX_OutboxMessages_Status_NextAttemptAtUtc_LeaseExpiresAtUtc",
                table: "OutboxMessages");

            migrationBuilder.DropIndex(
                name: "IX_CustomQuotes_CustomRequestId_VersionNumber",
                table: "CustomQuotes");

            migrationBuilder.DropIndex(
                name: "IX_CodRemittances_ShipmentId",
                table: "CodRemittances");

            migrationBuilder.DropIndex(
                name: "IX_CodCollections_ShipmentId",
                table: "CodCollections");

            migrationBuilder.DropIndex(
                name: "IX_AddressAmendmentRequests_OrderId_VersionNumber",
                table: "AddressAmendmentRequests");

            migrationBuilder.DropColumn(
                name: "ClientParcelReference",
                table: "Shipments");

            migrationBuilder.DropColumn(
                name: "DispatchAttemptCount",
                table: "Shipments");

            migrationBuilder.DropColumn(
                name: "DispatchInitiatedAtUtc",
                table: "Shipments");

            migrationBuilder.DropColumn(
                name: "DispatchIntentState",
                table: "Shipments");

            migrationBuilder.DropColumn(
                name: "LastExternalError",
                table: "Shipments");

            migrationBuilder.DropColumn(
                name: "Channel",
                table: "OutboxMessages");

            migrationBuilder.DropColumn(
                name: "ClaimedByWorkerId",
                table: "OutboxMessages");

            migrationBuilder.DropColumn(
                name: "FencingToken",
                table: "OutboxMessages");

            migrationBuilder.DropColumn(
                name: "IsMarketing",
                table: "OutboxMessages");

            migrationBuilder.DropColumn(
                name: "LeaseExpiresAtUtc",
                table: "OutboxMessages");

            migrationBuilder.DropColumn(
                name: "NextAttemptAtUtc",
                table: "OutboxMessages");

            migrationBuilder.DropColumn(
                name: "Status",
                table: "OutboxMessages");
        }
    }
}
