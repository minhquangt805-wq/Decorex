using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Decorex.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class _008_Cluster6_ShippingExchangeReviews : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "AppealNotes",
                table: "ProductReviews",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "AppealedAtUtc",
                table: "ProductReviews",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "IsMediaHidden",
                table: "ProductReviews",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "MediaIdsJson",
                table: "ProductReviews",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ModerationReason",
                table: "ProductReviews",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SupplementComment",
                table: "ProductReviews",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SupplementMediaIdsJson",
                table: "ProductReviews",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "SupplementedAtUtc",
                table: "ProductReviews",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "AffectedQty",
                table: "AfterSalesCases",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<bool>(
                name: "CustomerAcceptedExchangeQuote",
                table: "AfterSalesCases",
                type: "boolean",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "DeltaObligationId",
                table: "AfterSalesCases",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "FeeResponsibility",
                table: "AfterSalesCases",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<long>(
                name: "OldItemCreditVnd",
                table: "AfterSalesCases",
                type: "bigint",
                nullable: false,
                defaultValue: 0L);

            migrationBuilder.AddColumn<Guid>(
                name: "OrderItemId",
                table: "AfterSalesCases",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "PriceDeltaVnd",
                table: "AfterSalesCases",
                type: "bigint",
                nullable: false,
                defaultValue: 0L);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "ReplacementDispatchedAtUtc",
                table: "AfterSalesCases",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "ReplacementUnitPriceVnd",
                table: "AfterSalesCases",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "ReplacementVariantId",
                table: "AfterSalesCases",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "ReturnReceivedAtUtc",
                table: "AfterSalesCases",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "SellerDiscountVnd",
                table: "AfterSalesCases",
                type: "bigint",
                nullable: false,
                defaultValue: 0L);

            migrationBuilder.CreateTable(
                name: "AddressAmendmentRequests",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    OrderId = table.Column<Guid>(type: "uuid", nullable: false),
                    RequestedByCustomerId = table.Column<string>(type: "text", nullable: false),
                    NewRecipientName = table.Column<string>(type: "text", nullable: false),
                    NewRecipientPhone = table.Column<string>(type: "text", nullable: false),
                    NewProvinceCode = table.Column<string>(type: "text", nullable: false),
                    NewWardCode = table.Column<string>(type: "text", nullable: false),
                    NewStreetLine = table.Column<string>(type: "text", nullable: false),
                    ShippingFeeDeltaVnd = table.Column<long>(type: "bigint", nullable: false),
                    Status = table.Column<string>(type: "text", nullable: false),
                    SellerNotes = table.Column<string>(type: "text", nullable: true),
                    ReviewedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AddressAmendmentRequests", x => x.Id);
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "AddressAmendmentRequests");

            migrationBuilder.DropColumn(
                name: "AppealNotes",
                table: "ProductReviews");

            migrationBuilder.DropColumn(
                name: "AppealedAtUtc",
                table: "ProductReviews");

            migrationBuilder.DropColumn(
                name: "IsMediaHidden",
                table: "ProductReviews");

            migrationBuilder.DropColumn(
                name: "MediaIdsJson",
                table: "ProductReviews");

            migrationBuilder.DropColumn(
                name: "ModerationReason",
                table: "ProductReviews");

            migrationBuilder.DropColumn(
                name: "SupplementComment",
                table: "ProductReviews");

            migrationBuilder.DropColumn(
                name: "SupplementMediaIdsJson",
                table: "ProductReviews");

            migrationBuilder.DropColumn(
                name: "SupplementedAtUtc",
                table: "ProductReviews");

            migrationBuilder.DropColumn(
                name: "AffectedQty",
                table: "AfterSalesCases");

            migrationBuilder.DropColumn(
                name: "CustomerAcceptedExchangeQuote",
                table: "AfterSalesCases");

            migrationBuilder.DropColumn(
                name: "DeltaObligationId",
                table: "AfterSalesCases");

            migrationBuilder.DropColumn(
                name: "FeeResponsibility",
                table: "AfterSalesCases");

            migrationBuilder.DropColumn(
                name: "OldItemCreditVnd",
                table: "AfterSalesCases");

            migrationBuilder.DropColumn(
                name: "OrderItemId",
                table: "AfterSalesCases");

            migrationBuilder.DropColumn(
                name: "PriceDeltaVnd",
                table: "AfterSalesCases");

            migrationBuilder.DropColumn(
                name: "ReplacementDispatchedAtUtc",
                table: "AfterSalesCases");

            migrationBuilder.DropColumn(
                name: "ReplacementUnitPriceVnd",
                table: "AfterSalesCases");

            migrationBuilder.DropColumn(
                name: "ReplacementVariantId",
                table: "AfterSalesCases");

            migrationBuilder.DropColumn(
                name: "ReturnReceivedAtUtc",
                table: "AfterSalesCases");

            migrationBuilder.DropColumn(
                name: "SellerDiscountVnd",
                table: "AfterSalesCases");
        }
    }
}
