using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Decorex.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class _007_Cluster5_CartVouchersDeposits : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "AllowCustomItems",
                table: "Vouchers",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "AssignedCustomerId",
                table: "Vouchers",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "Group",
                table: "Vouchers",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<string>(
                name: "IncompatibleWithGroupsCsv",
                table: "Vouchers",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "IsPrivate",
                table: "Vouchers",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<int>(
                name: "PerCustomerLimit",
                table: "Vouchers",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<string>(
                name: "AppliedVoucherCodesJson",
                table: "Orders",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "IdempotencyKey",
                table: "Orders",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "ShippingVoucherDiscountVnd",
                table: "Orders",
                type: "bigint",
                nullable: false,
                defaultValue: 0L);

            migrationBuilder.CreateIndex(
                name: "IX_Orders_CustomerId_IdempotencyKey",
                table: "Orders",
                columns: new[] { "CustomerId", "IdempotencyKey" },
                unique: true,
                filter: "\"IdempotencyKey\" IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Orders_CustomerId_IdempotencyKey",
                table: "Orders");

            migrationBuilder.DropColumn(
                name: "AllowCustomItems",
                table: "Vouchers");

            migrationBuilder.DropColumn(
                name: "AssignedCustomerId",
                table: "Vouchers");

            migrationBuilder.DropColumn(
                name: "Group",
                table: "Vouchers");

            migrationBuilder.DropColumn(
                name: "IncompatibleWithGroupsCsv",
                table: "Vouchers");

            migrationBuilder.DropColumn(
                name: "IsPrivate",
                table: "Vouchers");

            migrationBuilder.DropColumn(
                name: "PerCustomerLimit",
                table: "Vouchers");

            migrationBuilder.DropColumn(
                name: "AppliedVoucherCodesJson",
                table: "Orders");

            migrationBuilder.DropColumn(
                name: "IdempotencyKey",
                table: "Orders");

            migrationBuilder.DropColumn(
                name: "ShippingVoucherDiscountVnd",
                table: "Orders");
        }
    }
}
