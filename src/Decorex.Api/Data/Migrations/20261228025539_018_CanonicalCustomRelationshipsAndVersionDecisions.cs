using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Decorex.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class _018_CanonicalCustomRelationshipsAndVersionDecisions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // The old dev seeder sometimes populated navigation only. A zero canonical key is not a conflicting identity;
            // recover it from the existing validated FK. Never overwrite a non-zero canonical key.
            migrationBuilder.Sql("""
                UPDATE "FinishedProductProofs" SET "CustomRequestId" = "CustomDesignRequestId" WHERE "CustomRequestId" = '00000000-0000-0000-0000-000000000000' AND "CustomDesignRequestId" IS NOT NULL;
                UPDATE "CustomQuotes" SET "CustomRequestId" = "CustomDesignRequestId" WHERE "CustomRequestId" = '00000000-0000-0000-0000-000000000000' AND "CustomDesignRequestId" IS NOT NULL;
                UPDATE "CustomDesignRevisions" SET "CustomRequestId" = "CustomDesignRequestId" WHERE "CustomRequestId" = '00000000-0000-0000-0000-000000000000' AND "CustomDesignRequestId" IS NOT NULL;
                UPDATE "CustomDesignMessages" SET "CustomRequestId" = "CustomDesignRequestId" WHERE "CustomRequestId" = '00000000-0000-0000-0000-000000000000' AND "CustomDesignRequestId" IS NOT NULL;
                UPDATE "CustomChangeProposals" SET "CustomRequestId" = "CustomDesignRequestId" WHERE "CustomRequestId" = '00000000-0000-0000-0000-000000000000' AND "CustomDesignRequestId" IS NOT NULL;
                UPDATE "CommercializationConsents" c SET "CustomRequestId" = r."Id" FROM "CustomDesignRequests" r WHERE c."CustomRequestId" = '00000000-0000-0000-0000-000000000000' AND r."CommercializationConsentId" = c."Id";
                """);
            // No silent reassignment: contradictory legacy relationships abort the migration transaction intact.
            migrationBuilder.Sql("""
                DO $$ BEGIN
                    IF EXISTS (SELECT 1 FROM "FinishedProductProofs" c WHERE c."CustomDesignRequestId" IS NOT NULL AND c."CustomDesignRequestId" <> c."CustomRequestId") THEN RAISE EXCEPTION 'Conflicting canonical custom relationship: FinishedProductProofs'; END IF;
                    IF EXISTS (SELECT 1 FROM "CustomQuotes" c WHERE c."CustomDesignRequestId" IS NOT NULL AND c."CustomDesignRequestId" <> c."CustomRequestId") THEN RAISE EXCEPTION 'Conflicting canonical custom relationship: CustomQuotes'; END IF;
                    IF EXISTS (SELECT 1 FROM "CustomDesignRevisions" c WHERE c."CustomDesignRequestId" IS NOT NULL AND c."CustomDesignRequestId" <> c."CustomRequestId") THEN RAISE EXCEPTION 'Conflicting canonical custom relationship: CustomDesignRevisions'; END IF;
                    IF EXISTS (SELECT 1 FROM "CustomDesignMessages" c WHERE c."CustomDesignRequestId" IS NOT NULL AND c."CustomDesignRequestId" <> c."CustomRequestId") THEN RAISE EXCEPTION 'Conflicting canonical custom relationship: CustomDesignMessages'; END IF;
                    IF EXISTS (SELECT 1 FROM "CustomChangeProposals" c WHERE c."CustomDesignRequestId" IS NOT NULL AND c."CustomDesignRequestId" <> c."CustomRequestId") THEN RAISE EXCEPTION 'Conflicting canonical custom relationship: CustomChangeProposals'; END IF;
                    IF EXISTS (SELECT 1 FROM "CustomDesignRequests" r JOIN "CommercializationConsents" c ON c."Id" = r."CommercializationConsentId" WHERE c."CustomRequestId" <> r."Id") THEN RAISE EXCEPTION 'Conflicting commercialization relationship'; END IF;
                END $$;
                """);
            migrationBuilder.DropForeignKey(
                name: "FK_CustomChangeProposals_CustomDesignRequests_CustomDesignRequ~",
                table: "CustomChangeProposals");

            migrationBuilder.DropForeignKey(
                name: "FK_CustomDesignMessages_CustomDesignRequests_CustomDesignReque~",
                table: "CustomDesignMessages");

            migrationBuilder.DropForeignKey(
                name: "FK_CustomDesignRequests_CommercializationConsents_Commercializ~",
                table: "CustomDesignRequests");

            migrationBuilder.DropForeignKey(
                name: "FK_CustomDesignRevisions_CustomDesignRequests_CustomDesignRequ~",
                table: "CustomDesignRevisions");

            migrationBuilder.DropForeignKey(
                name: "FK_CustomQuotes_CustomDesignRequests_CustomDesignRequestId",
                table: "CustomQuotes");

            migrationBuilder.DropForeignKey(
                name: "FK_FinishedProductProofs_CustomDesignRequests_CustomDesignRequ~",
                table: "FinishedProductProofs");

            migrationBuilder.DropIndex(
                name: "IX_FinishedProductProofs_CustomDesignRequestId",
                table: "FinishedProductProofs");

            migrationBuilder.DropIndex(
                name: "IX_CustomQuotes_CustomDesignRequestId",
                table: "CustomQuotes");

            migrationBuilder.DropIndex(
                name: "IX_CustomDesignRevisions_CustomDesignRequestId",
                table: "CustomDesignRevisions");

            migrationBuilder.DropIndex(
                name: "IX_CustomDesignRequests_CommercializationConsentId",
                table: "CustomDesignRequests");

            migrationBuilder.DropIndex(
                name: "IX_CustomDesignMessages_CustomDesignRequestId",
                table: "CustomDesignMessages");

            migrationBuilder.DropIndex(
                name: "IX_CustomChangeProposals_CustomDesignRequestId",
                table: "CustomChangeProposals");

            migrationBuilder.DropColumn(
                name: "CustomDesignRequestId",
                table: "FinishedProductProofs");

            migrationBuilder.DropColumn(
                name: "CustomDesignRequestId",
                table: "CustomQuotes");

            migrationBuilder.DropColumn(
                name: "CustomDesignRequestId",
                table: "CustomDesignRevisions");

            migrationBuilder.DropColumn(
                name: "CommercializationConsentId",
                table: "CustomDesignRequests");

            migrationBuilder.DropColumn(
                name: "CustomDesignRequestId",
                table: "CustomDesignMessages");

            migrationBuilder.DropColumn(
                name: "CustomDesignRequestId",
                table: "CustomChangeProposals");

            migrationBuilder.AddColumn<string>(
                name: "ChangeRequestReason",
                table: "FinishedProductProofs",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "ChangesRequestedAtUtc",
                table: "FinishedProductProofs",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ChangeRequestReason",
                table: "CustomQuotes",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "ChangesRequestedAtUtc",
                table: "CustomQuotes",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ChangeRequestReason",
                table: "CustomDesignRevisions",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "ChangesRequestedAtUtc",
                table: "CustomDesignRevisions",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_FinishedProductProofs_CustomRequestId_VersionNumber",
                table: "FinishedProductProofs",
                columns: new[] { "CustomRequestId", "VersionNumber" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_CustomDesignRevisions_CustomRequestId_VersionNumber",
                table: "CustomDesignRevisions",
                columns: new[] { "CustomRequestId", "VersionNumber" },
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_CommercializationConsents_CustomDesignRequests_CustomReques~",
                table: "CommercializationConsents",
                column: "CustomRequestId",
                principalTable: "CustomDesignRequests",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_CustomChangeProposals_CustomDesignRequests_CustomRequestId",
                table: "CustomChangeProposals",
                column: "CustomRequestId",
                principalTable: "CustomDesignRequests",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_CustomDesignMessages_CustomDesignRequests_CustomRequestId",
                table: "CustomDesignMessages",
                column: "CustomRequestId",
                principalTable: "CustomDesignRequests",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_CustomDesignRevisions_CustomDesignRequests_CustomRequestId",
                table: "CustomDesignRevisions",
                column: "CustomRequestId",
                principalTable: "CustomDesignRequests",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_CustomQuotes_CustomDesignRequests_CustomRequestId",
                table: "CustomQuotes",
                column: "CustomRequestId",
                principalTable: "CustomDesignRequests",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_FinishedProductProofs_CustomDesignRequests_CustomRequestId",
                table: "FinishedProductProofs",
                column: "CustomRequestId",
                principalTable: "CustomDesignRequests",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Rolling back after real change decisions exist would destroy evidence; refuse instead.
            migrationBuilder.Sql("""
                DO $$ BEGIN
                    IF EXISTS (SELECT 1 FROM "CustomQuotes" WHERE "ChangesRequestedAtUtc" IS NOT NULL OR "ChangeRequestReason" IS NOT NULL)
                    OR EXISTS (SELECT 1 FROM "CustomDesignRevisions" WHERE "ChangesRequestedAtUtc" IS NOT NULL OR "ChangeRequestReason" IS NOT NULL)
                    OR EXISTS (SELECT 1 FROM "FinishedProductProofs" WHERE "ChangesRequestedAtUtc" IS NOT NULL OR "ChangeRequestReason" IS NOT NULL) THEN RAISE EXCEPTION 'Cannot downgrade while version decisions exist'; END IF;
                END $$;
                """);
            migrationBuilder.DropForeignKey(
                name: "FK_CommercializationConsents_CustomDesignRequests_CustomReques~",
                table: "CommercializationConsents");

            migrationBuilder.DropForeignKey(
                name: "FK_CustomChangeProposals_CustomDesignRequests_CustomRequestId",
                table: "CustomChangeProposals");

            migrationBuilder.DropForeignKey(
                name: "FK_CustomDesignMessages_CustomDesignRequests_CustomRequestId",
                table: "CustomDesignMessages");

            migrationBuilder.DropForeignKey(
                name: "FK_CustomDesignRevisions_CustomDesignRequests_CustomRequestId",
                table: "CustomDesignRevisions");

            migrationBuilder.DropForeignKey(
                name: "FK_CustomQuotes_CustomDesignRequests_CustomRequestId",
                table: "CustomQuotes");

            migrationBuilder.DropForeignKey(
                name: "FK_FinishedProductProofs_CustomDesignRequests_CustomRequestId",
                table: "FinishedProductProofs");

            migrationBuilder.DropIndex(
                name: "IX_FinishedProductProofs_CustomRequestId_VersionNumber",
                table: "FinishedProductProofs");

            migrationBuilder.DropIndex(
                name: "IX_CustomDesignRevisions_CustomRequestId_VersionNumber",
                table: "CustomDesignRevisions");

            migrationBuilder.DropColumn(
                name: "ChangeRequestReason",
                table: "FinishedProductProofs");

            migrationBuilder.DropColumn(
                name: "ChangesRequestedAtUtc",
                table: "FinishedProductProofs");

            migrationBuilder.DropColumn(
                name: "ChangeRequestReason",
                table: "CustomQuotes");

            migrationBuilder.DropColumn(
                name: "ChangesRequestedAtUtc",
                table: "CustomQuotes");

            migrationBuilder.DropColumn(
                name: "ChangeRequestReason",
                table: "CustomDesignRevisions");

            migrationBuilder.DropColumn(
                name: "ChangesRequestedAtUtc",
                table: "CustomDesignRevisions");

            migrationBuilder.AddColumn<Guid>(
                name: "CustomDesignRequestId",
                table: "FinishedProductProofs",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "CustomDesignRequestId",
                table: "CustomQuotes",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "CustomDesignRequestId",
                table: "CustomDesignRevisions",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "CommercializationConsentId",
                table: "CustomDesignRequests",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "CustomDesignRequestId",
                table: "CustomDesignMessages",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "CustomDesignRequestId",
                table: "CustomChangeProposals",
                type: "uuid",
                nullable: true);

            migrationBuilder.Sql("""
                UPDATE "FinishedProductProofs" SET "CustomDesignRequestId" = "CustomRequestId";
                UPDATE "CustomQuotes" SET "CustomDesignRequestId" = "CustomRequestId";
                UPDATE "CustomDesignRevisions" SET "CustomDesignRequestId" = "CustomRequestId";
                UPDATE "CustomDesignMessages" SET "CustomDesignRequestId" = "CustomRequestId";
                UPDATE "CustomChangeProposals" SET "CustomDesignRequestId" = "CustomRequestId";
                UPDATE "CustomDesignRequests" r SET "CommercializationConsentId" = c."Id" FROM "CommercializationConsents" c WHERE c."CustomRequestId" = r."Id";
                """);

            migrationBuilder.CreateIndex(
                name: "IX_FinishedProductProofs_CustomDesignRequestId",
                table: "FinishedProductProofs",
                column: "CustomDesignRequestId");

            migrationBuilder.CreateIndex(
                name: "IX_CustomQuotes_CustomDesignRequestId",
                table: "CustomQuotes",
                column: "CustomDesignRequestId");

            migrationBuilder.CreateIndex(
                name: "IX_CustomDesignRevisions_CustomDesignRequestId",
                table: "CustomDesignRevisions",
                column: "CustomDesignRequestId");

            migrationBuilder.CreateIndex(
                name: "IX_CustomDesignRequests_CommercializationConsentId",
                table: "CustomDesignRequests",
                column: "CommercializationConsentId");

            migrationBuilder.CreateIndex(
                name: "IX_CustomDesignMessages_CustomDesignRequestId",
                table: "CustomDesignMessages",
                column: "CustomDesignRequestId");

            migrationBuilder.CreateIndex(
                name: "IX_CustomChangeProposals_CustomDesignRequestId",
                table: "CustomChangeProposals",
                column: "CustomDesignRequestId");

            migrationBuilder.AddForeignKey(
                name: "FK_CustomChangeProposals_CustomDesignRequests_CustomDesignRequ~",
                table: "CustomChangeProposals",
                column: "CustomDesignRequestId",
                principalTable: "CustomDesignRequests",
                principalColumn: "Id");

            migrationBuilder.AddForeignKey(
                name: "FK_CustomDesignMessages_CustomDesignRequests_CustomDesignReque~",
                table: "CustomDesignMessages",
                column: "CustomDesignRequestId",
                principalTable: "CustomDesignRequests",
                principalColumn: "Id");

            migrationBuilder.AddForeignKey(
                name: "FK_CustomDesignRequests_CommercializationConsents_Commercializ~",
                table: "CustomDesignRequests",
                column: "CommercializationConsentId",
                principalTable: "CommercializationConsents",
                principalColumn: "Id");

            migrationBuilder.AddForeignKey(
                name: "FK_CustomDesignRevisions_CustomDesignRequests_CustomDesignRequ~",
                table: "CustomDesignRevisions",
                column: "CustomDesignRequestId",
                principalTable: "CustomDesignRequests",
                principalColumn: "Id");

            migrationBuilder.AddForeignKey(
                name: "FK_CustomQuotes_CustomDesignRequests_CustomDesignRequestId",
                table: "CustomQuotes",
                column: "CustomDesignRequestId",
                principalTable: "CustomDesignRequests",
                principalColumn: "Id");

            migrationBuilder.AddForeignKey(
                name: "FK_FinishedProductProofs_CustomDesignRequests_CustomDesignRequ~",
                table: "FinishedProductProofs",
                column: "CustomDesignRequestId",
                principalTable: "CustomDesignRequests",
                principalColumn: "Id");
        }
    }
}
