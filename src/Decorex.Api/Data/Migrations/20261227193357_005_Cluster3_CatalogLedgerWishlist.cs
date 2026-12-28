using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Decorex.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class _005_Cluster3_CatalogLedgerWishlist : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "ColorCode",
                table: "ProductVariants",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ColorNameEn",
                table: "ProductVariants",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ColorNameVi",
                table: "ProductVariants",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "DepositFixedVndOverride",
                table: "ProductVariants",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "DepositModeOverride",
                table: "ProductVariants",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "DepositPercentOverride",
                table: "ProductVariants",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SizeCode",
                table: "ProductVariants",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SizeNameEn",
                table: "ProductVariants",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SizeNameVi",
                table: "ProductVariants",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "NormalizedSearchText",
                table: "Products",
                type: "text",
                nullable: false,
                defaultValue: "");

            migrationBuilder.CreateTable(
                name: "InventoryMovements",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    VariantId = table.Column<Guid>(type: "uuid", nullable: false),
                    MovementType = table.Column<int>(type: "integer", nullable: false),
                    QuantityDelta = table.Column<int>(type: "integer", nullable: false),
                    OnHandAfter = table.Column<int>(type: "integer", nullable: false),
                    ReservedAfter = table.Column<int>(type: "integer", nullable: false),
                    BackorderUsedAfter = table.Column<int>(type: "integer", nullable: false),
                    ReferenceType = table.Column<string>(type: "text", nullable: true),
                    ReferenceId = table.Column<string>(type: "text", nullable: true),
                    Reason = table.Column<string>(type: "text", nullable: false),
                    ActorUserId = table.Column<string>(type: "text", nullable: false),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_InventoryMovements", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "LargeQuantityRequests",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    CustomerId = table.Column<string>(type: "text", nullable: false),
                    VariantId = table.Column<Guid>(type: "uuid", nullable: false),
                    RequestedQty = table.Column<int>(type: "integer", nullable: false),
                    DesiredDate = table.Column<DateOnly>(type: "date", nullable: true),
                    CustomerNotes = table.Column<string>(type: "text", nullable: false),
                    Status = table.Column<string>(type: "text", nullable: false),
                    ProposedUnitPriceVnd = table.Column<long>(type: "bigint", nullable: true),
                    ProposedDepositVnd = table.Column<long>(type: "bigint", nullable: true),
                    ProposedLeadTimeDays = table.Column<int>(type: "integer", nullable: true),
                    SellerNotes = table.Column<string>(type: "text", nullable: true),
                    ConvertedOrderId = table.Column<Guid>(type: "uuid", nullable: true),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LargeQuantityRequests", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "ProductImages",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ProductId = table.Column<Guid>(type: "uuid", nullable: false),
                    MediaId = table.Column<Guid>(type: "uuid", nullable: true),
                    ImageUrl = table.Column<string>(type: "text", nullable: false),
                    AltTextVi = table.Column<string>(type: "text", nullable: false),
                    AltTextEn = table.Column<string>(type: "text", nullable: false),
                    DisplayOrder = table.Column<int>(type: "integer", nullable: false),
                    IsCover = table.Column<bool>(type: "boolean", nullable: false),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ProductImages", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ProductImages_Products_ProductId",
                        column: x => x.ProductId,
                        principalTable: "Products",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "ProductOccasions",
                columns: table => new
                {
                    ProductId = table.Column<Guid>(type: "uuid", nullable: false),
                    OccasionId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ProductOccasions", x => new { x.ProductId, x.OccasionId });
                    table.ForeignKey(
                        name: "FK_ProductOccasions_Occasions_OccasionId",
                        column: x => x.OccasionId,
                        principalTable: "Occasions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_ProductOccasions_Products_ProductId",
                        column: x => x.ProductId,
                        principalTable: "Products",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "RecipientGroups",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Slug = table.Column<string>(type: "text", nullable: false),
                    NameVi = table.Column<string>(type: "text", nullable: false),
                    NameEn = table.Column<string>(type: "text", nullable: false),
                    DisplayOrder = table.Column<int>(type: "integer", nullable: false),
                    IsActive = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RecipientGroups", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "WishlistItems",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    CustomerId = table.Column<string>(type: "text", nullable: false),
                    VariantId = table.Column<Guid>(type: "uuid", nullable: false),
                    NotifyInAppOnRestock = table.Column<bool>(type: "boolean", nullable: false),
                    NotifyEmailOnRestock = table.Column<bool>(type: "boolean", nullable: false),
                    LastNotifiedEpisodeKey = table.Column<string>(type: "text", nullable: true),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_WishlistItems", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "ProductRecipients",
                columns: table => new
                {
                    ProductId = table.Column<Guid>(type: "uuid", nullable: false),
                    RecipientGroupId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ProductRecipients", x => new { x.ProductId, x.RecipientGroupId });
                    table.ForeignKey(
                        name: "FK_ProductRecipients_Products_ProductId",
                        column: x => x.ProductId,
                        principalTable: "Products",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_ProductRecipients_RecipientGroups_RecipientGroupId",
                        column: x => x.RecipientGroupId,
                        principalTable: "RecipientGroups",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Products_NormalizedSearchText",
                table: "Products",
                column: "NormalizedSearchText");

            migrationBuilder.CreateIndex(
                name: "IX_InventoryMovements_VariantId_CreatedAtUtc",
                table: "InventoryMovements",
                columns: new[] { "VariantId", "CreatedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_ProductImages_ProductId_DisplayOrder",
                table: "ProductImages",
                columns: new[] { "ProductId", "DisplayOrder" });

            migrationBuilder.CreateIndex(
                name: "IX_ProductOccasions_OccasionId",
                table: "ProductOccasions",
                column: "OccasionId");

            migrationBuilder.CreateIndex(
                name: "IX_ProductRecipients_RecipientGroupId",
                table: "ProductRecipients",
                column: "RecipientGroupId");

            migrationBuilder.CreateIndex(
                name: "IX_RecipientGroups_Slug",
                table: "RecipientGroups",
                column: "Slug",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_WishlistItems_CustomerId_VariantId",
                table: "WishlistItems",
                columns: new[] { "CustomerId", "VariantId" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "InventoryMovements");

            migrationBuilder.DropTable(
                name: "LargeQuantityRequests");

            migrationBuilder.DropTable(
                name: "ProductImages");

            migrationBuilder.DropTable(
                name: "ProductOccasions");

            migrationBuilder.DropTable(
                name: "ProductRecipients");

            migrationBuilder.DropTable(
                name: "WishlistItems");

            migrationBuilder.DropTable(
                name: "RecipientGroups");

            migrationBuilder.DropIndex(
                name: "IX_Products_NormalizedSearchText",
                table: "Products");

            migrationBuilder.DropColumn(
                name: "ColorCode",
                table: "ProductVariants");

            migrationBuilder.DropColumn(
                name: "ColorNameEn",
                table: "ProductVariants");

            migrationBuilder.DropColumn(
                name: "ColorNameVi",
                table: "ProductVariants");

            migrationBuilder.DropColumn(
                name: "DepositFixedVndOverride",
                table: "ProductVariants");

            migrationBuilder.DropColumn(
                name: "DepositModeOverride",
                table: "ProductVariants");

            migrationBuilder.DropColumn(
                name: "DepositPercentOverride",
                table: "ProductVariants");

            migrationBuilder.DropColumn(
                name: "SizeCode",
                table: "ProductVariants");

            migrationBuilder.DropColumn(
                name: "SizeNameEn",
                table: "ProductVariants");

            migrationBuilder.DropColumn(
                name: "SizeNameVi",
                table: "ProductVariants");

            migrationBuilder.DropColumn(
                name: "NormalizedSearchText",
                table: "Products");
        }
    }
}
