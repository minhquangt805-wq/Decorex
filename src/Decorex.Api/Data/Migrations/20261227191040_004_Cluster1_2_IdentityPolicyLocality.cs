using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Decorex.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class _004_Cluster1_2_IdentityPolicyLocality : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "CatalogDepositMode",
                table: "StoreSettings",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<bool>(
                name: "CodAllowedForCustom",
                table: "StoreSettings",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "CodAllowedForMadeToOrder",
                table: "StoreSettings",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "CodAllowedForStocked",
                table: "StoreSettings",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<long>(
                name: "DefaultCatalogDepositFixedVnd",
                table: "StoreSettings",
                type: "bigint",
                nullable: false,
                defaultValue: 0L);

            migrationBuilder.AddColumn<string>(
                name: "FaviconMediaUrl",
                table: "StoreSettings",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "LogoMediaUrl",
                table: "StoreSettings",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "MadeToOrderDepositFixedVnd",
                table: "StoreSettings",
                type: "bigint",
                nullable: false,
                defaultValue: 0L);

            migrationBuilder.AddColumn<int>(
                name: "MadeToOrderDepositMode",
                table: "StoreSettings",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "SettingsVersion",
                table: "StoreSettings",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<string>(
                name: "SocialFacebookUrl",
                table: "StoreSettings",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SocialInstagramUrl",
                table: "StoreSettings",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SocialTiktokUrl",
                table: "StoreSettings",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SocialZaloUrl",
                table: "StoreSettings",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SupportHoursJson",
                table: "StoreSettings",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "TaglineEn",
                table: "StoreSettings",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "TaglineVi",
                table: "StoreSettings",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "RevokedAtUtc",
                table: "SellerInvitations",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ContentHashSha256",
                table: "PolicyVersions",
                type: "text",
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<int>(
                name: "PublishedVersionNumber",
                table: "PolicyDocuments",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<bool>(
                name: "RequiredForRegistration",
                table: "PolicyDocuments",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "NormalizedName",
                table: "LocalityWards",
                type: "text",
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "NormalizedName",
                table: "LocalityProvinces",
                type: "text",
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<Guid>(
                name: "AvatarMediaId",
                table: "AspNetUsers",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "LeaderboardDisplayName",
                table: "AspNetUsers",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "LeaderboardPublicConsent",
                table: "AspNetUsers",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "MarketingOptIn",
                table: "AspNetUsers",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "MfaEnabled",
                table: "AspNetUsers",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "MfaSecretProtected",
                table: "AspNetUsers",
                type: "text",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "EmailVerificationTokens",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    UserId = table.Column<string>(type: "text", nullable: false),
                    Email = table.Column<string>(type: "text", nullable: false),
                    Purpose = table.Column<string>(type: "text", nullable: false),
                    CodeHash = table.Column<string>(type: "text", nullable: false),
                    AttemptCount = table.Column<int>(type: "integer", nullable: false),
                    MaxAttempts = table.Column<int>(type: "integer", nullable: false),
                    ExpiresAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    LastSentAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ConsumedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_EmailVerificationTokens", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "LocalityCatalogMeta",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    Version = table.Column<string>(type: "text", nullable: false),
                    SourceName = table.Column<string>(type: "text", nullable: false),
                    ChecksumSha256 = table.Column<string>(type: "text", nullable: false),
                    ProvinceCount = table.Column<int>(type: "integer", nullable: false),
                    WardCount = table.Column<int>(type: "integer", nullable: false),
                    ImportedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LocalityCatalogMeta", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "PolicyAcceptanceRecords",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    UserId = table.Column<string>(type: "text", nullable: false),
                    PolicyDocumentId = table.Column<Guid>(type: "uuid", nullable: false),
                    PolicyVersionId = table.Column<Guid>(type: "uuid", nullable: false),
                    PolicySlug = table.Column<string>(type: "text", nullable: false),
                    VersionNumber = table.Column<int>(type: "integer", nullable: false),
                    ContentHashSha256 = table.Column<string>(type: "text", nullable: false),
                    Language = table.Column<string>(type: "text", nullable: false),
                    Context = table.Column<string>(type: "text", nullable: false),
                    AcceptedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PolicyAcceptanceRecords", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_LocalityWards_ProvinceCode_NormalizedName",
                table: "LocalityWards",
                columns: new[] { "ProvinceCode", "NormalizedName" });

            migrationBuilder.CreateIndex(
                name: "IX_LocalityProvinces_NormalizedName",
                table: "LocalityProvinces",
                column: "NormalizedName");

            migrationBuilder.CreateIndex(
                name: "IX_EmailVerificationTokens_UserId_CreatedAtUtc",
                table: "EmailVerificationTokens",
                columns: new[] { "UserId", "CreatedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_PolicyAcceptanceRecords_UserId_PolicySlug_VersionNumber",
                table: "PolicyAcceptanceRecords",
                columns: new[] { "UserId", "PolicySlug", "VersionNumber" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "EmailVerificationTokens");

            migrationBuilder.DropTable(
                name: "LocalityCatalogMeta");

            migrationBuilder.DropTable(
                name: "PolicyAcceptanceRecords");

            migrationBuilder.DropIndex(
                name: "IX_LocalityWards_ProvinceCode_NormalizedName",
                table: "LocalityWards");

            migrationBuilder.DropIndex(
                name: "IX_LocalityProvinces_NormalizedName",
                table: "LocalityProvinces");

            migrationBuilder.DropColumn(
                name: "CatalogDepositMode",
                table: "StoreSettings");

            migrationBuilder.DropColumn(
                name: "CodAllowedForCustom",
                table: "StoreSettings");

            migrationBuilder.DropColumn(
                name: "CodAllowedForMadeToOrder",
                table: "StoreSettings");

            migrationBuilder.DropColumn(
                name: "CodAllowedForStocked",
                table: "StoreSettings");

            migrationBuilder.DropColumn(
                name: "DefaultCatalogDepositFixedVnd",
                table: "StoreSettings");

            migrationBuilder.DropColumn(
                name: "FaviconMediaUrl",
                table: "StoreSettings");

            migrationBuilder.DropColumn(
                name: "LogoMediaUrl",
                table: "StoreSettings");

            migrationBuilder.DropColumn(
                name: "MadeToOrderDepositFixedVnd",
                table: "StoreSettings");

            migrationBuilder.DropColumn(
                name: "MadeToOrderDepositMode",
                table: "StoreSettings");

            migrationBuilder.DropColumn(
                name: "SettingsVersion",
                table: "StoreSettings");

            migrationBuilder.DropColumn(
                name: "SocialFacebookUrl",
                table: "StoreSettings");

            migrationBuilder.DropColumn(
                name: "SocialInstagramUrl",
                table: "StoreSettings");

            migrationBuilder.DropColumn(
                name: "SocialTiktokUrl",
                table: "StoreSettings");

            migrationBuilder.DropColumn(
                name: "SocialZaloUrl",
                table: "StoreSettings");

            migrationBuilder.DropColumn(
                name: "SupportHoursJson",
                table: "StoreSettings");

            migrationBuilder.DropColumn(
                name: "TaglineEn",
                table: "StoreSettings");

            migrationBuilder.DropColumn(
                name: "TaglineVi",
                table: "StoreSettings");

            migrationBuilder.DropColumn(
                name: "RevokedAtUtc",
                table: "SellerInvitations");

            migrationBuilder.DropColumn(
                name: "ContentHashSha256",
                table: "PolicyVersions");

            migrationBuilder.DropColumn(
                name: "PublishedVersionNumber",
                table: "PolicyDocuments");

            migrationBuilder.DropColumn(
                name: "RequiredForRegistration",
                table: "PolicyDocuments");

            migrationBuilder.DropColumn(
                name: "NormalizedName",
                table: "LocalityWards");

            migrationBuilder.DropColumn(
                name: "NormalizedName",
                table: "LocalityProvinces");

            migrationBuilder.DropColumn(
                name: "AvatarMediaId",
                table: "AspNetUsers");

            migrationBuilder.DropColumn(
                name: "LeaderboardDisplayName",
                table: "AspNetUsers");

            migrationBuilder.DropColumn(
                name: "LeaderboardPublicConsent",
                table: "AspNetUsers");

            migrationBuilder.DropColumn(
                name: "MarketingOptIn",
                table: "AspNetUsers");

            migrationBuilder.DropColumn(
                name: "MfaEnabled",
                table: "AspNetUsers");

            migrationBuilder.DropColumn(
                name: "MfaSecretProtected",
                table: "AspNetUsers");
        }
    }
}
