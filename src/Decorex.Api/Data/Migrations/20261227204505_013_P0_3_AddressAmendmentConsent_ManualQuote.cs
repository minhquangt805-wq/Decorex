using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Decorex.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class _013_P0_3_AddressAmendmentConsent_ManualQuote : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "ManualQuoteApprovedAtUtc",
                table: "Shipments",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ManualQuoteCarrierName",
                table: "Shipments",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "ManualQuoteCustomerApproved",
                table: "Shipments",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<long>(
                name: "ManualQuoteFeeVnd",
                table: "Shipments",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ManualQuoteNotes",
                table: "Shipments",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "ManualQuoteProposedAtUtc",
                table: "Shipments",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "OverrideProvinceCode",
                table: "Shipments",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "OverrideRecipientName",
                table: "Shipments",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "OverrideRecipientPhone",
                table: "Shipments",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "OverrideStreetLine",
                table: "Shipments",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "OverrideWardCode",
                table: "Shipments",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "AffectedShipmentIdsJson",
                table: "AddressAmendmentRequests",
                type: "text",
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<bool>(
                name: "CustomerAccepted",
                table: "AddressAmendmentRequests",
                type: "boolean",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "CustomerRespondedAtUtc",
                table: "AddressAmendmentRequests",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "CustomerResponseDeadlineUtc",
                table: "AddressAmendmentRequests",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "DecreaseRefundId",
                table: "AddressAmendmentRequests",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "DeltaObligationId",
                table: "AddressAmendmentRequests",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "PreviousAddressSnapshotJson",
                table: "AddressAmendmentRequests",
                type: "text",
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<Guid>(
                name: "TargetShipmentId",
                table: "AddressAmendmentRequests",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "VersionNumber",
                table: "AddressAmendmentRequests",
                type: "integer",
                nullable: false,
                defaultValue: 0);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "ManualQuoteApprovedAtUtc",
                table: "Shipments");

            migrationBuilder.DropColumn(
                name: "ManualQuoteCarrierName",
                table: "Shipments");

            migrationBuilder.DropColumn(
                name: "ManualQuoteCustomerApproved",
                table: "Shipments");

            migrationBuilder.DropColumn(
                name: "ManualQuoteFeeVnd",
                table: "Shipments");

            migrationBuilder.DropColumn(
                name: "ManualQuoteNotes",
                table: "Shipments");

            migrationBuilder.DropColumn(
                name: "ManualQuoteProposedAtUtc",
                table: "Shipments");

            migrationBuilder.DropColumn(
                name: "OverrideProvinceCode",
                table: "Shipments");

            migrationBuilder.DropColumn(
                name: "OverrideRecipientName",
                table: "Shipments");

            migrationBuilder.DropColumn(
                name: "OverrideRecipientPhone",
                table: "Shipments");

            migrationBuilder.DropColumn(
                name: "OverrideStreetLine",
                table: "Shipments");

            migrationBuilder.DropColumn(
                name: "OverrideWardCode",
                table: "Shipments");

            migrationBuilder.DropColumn(
                name: "AffectedShipmentIdsJson",
                table: "AddressAmendmentRequests");

            migrationBuilder.DropColumn(
                name: "CustomerAccepted",
                table: "AddressAmendmentRequests");

            migrationBuilder.DropColumn(
                name: "CustomerRespondedAtUtc",
                table: "AddressAmendmentRequests");

            migrationBuilder.DropColumn(
                name: "CustomerResponseDeadlineUtc",
                table: "AddressAmendmentRequests");

            migrationBuilder.DropColumn(
                name: "DecreaseRefundId",
                table: "AddressAmendmentRequests");

            migrationBuilder.DropColumn(
                name: "DeltaObligationId",
                table: "AddressAmendmentRequests");

            migrationBuilder.DropColumn(
                name: "PreviousAddressSnapshotJson",
                table: "AddressAmendmentRequests");

            migrationBuilder.DropColumn(
                name: "TargetShipmentId",
                table: "AddressAmendmentRequests");

            migrationBuilder.DropColumn(
                name: "VersionNumber",
                table: "AddressAmendmentRequests");
        }
    }
}
