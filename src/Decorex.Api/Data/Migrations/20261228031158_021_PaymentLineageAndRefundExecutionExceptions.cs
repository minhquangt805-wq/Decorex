using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Decorex.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class _021_PaymentLineageAndRefundExecutionExceptions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "ExecutionAttempt",
                table: "RefundRecords",
                type: "integer",
                nullable: false,
                defaultValue: 1);

            migrationBuilder.AddColumn<string>(
                name: "LastFailureReason",
                table: "RefundRecords",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "ParentPaymentTransactionId",
                table: "PaymentTransactions",
                type: "uuid",
                nullable: true);

            // Recover legacy derived balance lineage from the exact metadata written by prior services, without altering economic amounts.
            migrationBuilder.Sql("""
                UPDATE "PaymentTransactions" child SET "ParentPaymentTransactionId" = parent."Id"
                FROM "PaymentTransactions" parent WHERE child."Id" <> parent."Id" AND child."ProviderName" = parent."ProviderName"
                    AND child."RawPayloadJson"::jsonb->>'OriginalTxId' = parent."ProviderTransactionId";
                UPDATE "PaymentTransactions" child SET "ParentPaymentTransactionId" = parent."Id"
                FROM "PaymentTransactions" parent WHERE child."Id" <> parent."Id" AND child."ProviderName" = parent."ProviderName"
                    AND child."RawPayloadJson"::jsonb->>'SourceTransactionId' = parent."Id"::text;
                DO $$ BEGIN
                    IF EXISTS (SELECT 1 FROM "PaymentTransactions" WHERE ("RawPayloadJson"::jsonb ? 'OriginalTxId' OR "RawPayloadJson"::jsonb ? 'SourceTransactionId') AND "ParentPaymentTransactionId" IS NULL)
                    THEN RAISE EXCEPTION 'Unresolved legacy payment lineage requires reconciliation'; END IF;
                END $$;
                """);
            migrationBuilder.CreateIndex(
                name: "IX_RefundRecords_ExternalReference",
                table: "RefundRecords",
                column: "ExternalReference",
                unique: true,
                filter: "\"ExternalReference\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_PaymentTransactions_ParentPaymentTransactionId",
                table: "PaymentTransactions",
                column: "ParentPaymentTransactionId");

            migrationBuilder.AddForeignKey(
                name: "FK_PaymentTransactions_PaymentTransactions_ParentPaymentTransa~",
                table: "PaymentTransactions",
                column: "ParentPaymentTransactionId",
                principalTable: "PaymentTransactions",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_PaymentTransactions_PaymentTransactions_ParentPaymentTransa~",
                table: "PaymentTransactions");

            migrationBuilder.DropIndex(
                name: "IX_RefundRecords_ExternalReference",
                table: "RefundRecords");

            migrationBuilder.DropIndex(
                name: "IX_PaymentTransactions_ParentPaymentTransactionId",
                table: "PaymentTransactions");

            migrationBuilder.DropColumn(
                name: "ExecutionAttempt",
                table: "RefundRecords");

            migrationBuilder.DropColumn(
                name: "LastFailureReason",
                table: "RefundRecords");

            migrationBuilder.DropColumn(
                name: "ParentPaymentTransactionId",
                table: "PaymentTransactions");
        }
    }
}
