using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Decorex.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class _022_LargeQuantityVersionedAgreements : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "AgreedBulkLeadTimeDays",
                table: "Orders",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "LargeQuantityProposalVersion",
                table: "Orders",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "LargeQuantityRequestId",
                table: "Orders",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ProposalVersion",
                table: "LargeQuantityRequests",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.CreateTable(
                name: "LargeQuantityProposals",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    RequestId = table.Column<Guid>(type: "uuid", nullable: false),
                    Version = table.Column<int>(type: "integer", nullable: false),
                    Quantity = table.Column<int>(type: "integer", nullable: false),
                    UnitPriceVnd = table.Column<long>(type: "bigint", nullable: false),
                    DepositVnd = table.Column<long>(type: "bigint", nullable: false),
                    LeadTimeDays = table.Column<int>(type: "integer", nullable: false),
                    Notes = table.Column<string>(type: "text", nullable: true),
                    Status = table.Column<string>(type: "text", nullable: false),
                    ProposedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    RespondedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LargeQuantityProposals", x => x.Id);
                    table.ForeignKey(
                        name: "FK_LargeQuantityProposals_LargeQuantityRequests_RequestId",
                        column: x => x.RequestId,
                        principalTable: "LargeQuantityRequests",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            // Preserve the existing proposal as imported version 1 only when all economic fields are present.
            migrationBuilder.Sql("""
                INSERT INTO "LargeQuantityProposals" ("Id", "RequestId", "Version", "Quantity", "UnitPriceVnd", "DepositVnd", "LeadTimeDays", "Notes", "Status", "ProposedAtUtc", "RespondedAtUtc")
                SELECT "Id", "Id", 1, "RequestedQty", "ProposedUnitPriceVnd", "ProposedDepositVnd", "ProposedLeadTimeDays", "SellerNotes", "Status", "UpdatedAtUtc",
                    CASE WHEN "Status" IN ('Accepted','Rejected') THEN "UpdatedAtUtc" ELSE NULL END
                FROM "LargeQuantityRequests" WHERE "Status" IN ('Proposed','Accepted','Rejected') AND "ProposedUnitPriceVnd" IS NOT NULL AND "ProposedDepositVnd" IS NOT NULL AND "ProposedLeadTimeDays" IS NOT NULL;
                UPDATE "LargeQuantityRequests" r SET "ProposalVersion" = 1 WHERE EXISTS (SELECT 1 FROM "LargeQuantityProposals" p WHERE p."RequestId" = r."Id");
                """);
            migrationBuilder.CreateIndex(
                name: "IX_LargeQuantityProposals_RequestId_Version",
                table: "LargeQuantityProposals",
                columns: new[] { "RequestId", "Version" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "LargeQuantityProposals");

            migrationBuilder.DropColumn(
                name: "AgreedBulkLeadTimeDays",
                table: "Orders");

            migrationBuilder.DropColumn(
                name: "LargeQuantityProposalVersion",
                table: "Orders");

            migrationBuilder.DropColumn(
                name: "LargeQuantityRequestId",
                table: "Orders");

            migrationBuilder.DropColumn(
                name: "ProposalVersion",
                table: "LargeQuantityRequests");
        }
    }
}
