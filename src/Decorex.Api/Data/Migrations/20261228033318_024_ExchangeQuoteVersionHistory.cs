using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Decorex.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class _024_ExchangeQuoteVersionHistory : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "ExchangeQuoteHistoryJson",
                table: "AfterSalesCases",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ExchangeQuoteVersion",
                table: "AfterSalesCases",
                type: "integer",
                nullable: false,
                defaultValue: 0);
            migrationBuilder.Sql("""
                UPDATE "AfterSalesCases" SET "ExchangeQuoteVersion" = 1, "ExchangeQuoteHistoryJson" = jsonb_build_array(jsonb_build_object(
                    'Version', 1, 'ReplacementVariantId', "ReplacementVariantId", 'UnitPriceVnd', "ReplacementUnitPriceVnd",
                    'SellerDiscountVnd', "SellerDiscountVnd", 'PriceDeltaVnd', "PriceDeltaVnd", 'FeeResponsibility', "FeeResponsibility",
                    'ProposedAtUtc', "UpdatedAtUtc", 'Accepted', "CustomerAcceptedExchangeQuote"))::text
                WHERE "ReplacementVariantId" IS NOT NULL AND "ReplacementUnitPriceVnd" IS NOT NULL;
                """);

        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "ExchangeQuoteHistoryJson",
                table: "AfterSalesCases");

            migrationBuilder.DropColumn(
                name: "ExchangeQuoteVersion",
                table: "AfterSalesCases");
        }
    }
}
