using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Decorex.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class _019_InventoryNotificationEpisodesAndWishlistConsent : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<long>(
                name: "AvailabilityEpisode",
                table: "ProductVariants",
                type: "bigint",
                nullable: false,
                defaultValue: 0L);

            migrationBuilder.AddColumn<long>(
                name: "LowStockEpisode",
                table: "ProductVariants",
                type: "bigint",
                nullable: false,
                defaultValue: 0L);

            migrationBuilder.AddColumn<Guid>(
                name: "WishlistVariantId",
                table: "OutboxMessages",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "IsWebVisible",
                table: "Notifications",
                type: "boolean",
                nullable: false,
                defaultValue: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "AvailabilityEpisode",
                table: "ProductVariants");

            migrationBuilder.DropColumn(
                name: "LowStockEpisode",
                table: "ProductVariants");

            migrationBuilder.DropColumn(
                name: "WishlistVariantId",
                table: "OutboxMessages");

            migrationBuilder.DropColumn(
                name: "IsWebVisible",
                table: "Notifications");
        }
    }
}
