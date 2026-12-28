using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Decorex.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class _010_DotRemediation_Official3321Wards_HmacOtp_EncryptedMfa : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "IsOfficial",
                table: "LocalityWards",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "UnitType",
                table: "LocalityWards",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "IsOfficial",
                table: "LocalityProvinces",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "UnitType",
                table: "LocalityProvinces",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "CodeSalt",
                table: "EmailVerificationTokens",
                type: "text",
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "MfaPendingSecretProtected",
                table: "AspNetUsers",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "MfaRecoveryCodeHashesJson",
                table: "AspNetUsers",
                type: "text",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "IsOfficial",
                table: "LocalityWards");

            migrationBuilder.DropColumn(
                name: "UnitType",
                table: "LocalityWards");

            migrationBuilder.DropColumn(
                name: "IsOfficial",
                table: "LocalityProvinces");

            migrationBuilder.DropColumn(
                name: "UnitType",
                table: "LocalityProvinces");

            migrationBuilder.DropColumn(
                name: "CodeSalt",
                table: "EmailVerificationTokens");

            migrationBuilder.DropColumn(
                name: "MfaPendingSecretProtected",
                table: "AspNetUsers");

            migrationBuilder.DropColumn(
                name: "MfaRecoveryCodeHashesJson",
                table: "AspNetUsers");
        }
    }
}
