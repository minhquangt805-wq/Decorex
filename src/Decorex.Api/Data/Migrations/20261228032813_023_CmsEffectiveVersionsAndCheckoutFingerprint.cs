using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Decorex.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class _023_CmsEffectiveVersionsAndCheckoutFingerprint : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "RequestFingerprint",
                table: "Orders",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "CurrentVersionNumber",
                table: "CmsBlocks",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "PublishedVersionNumber",
                table: "CmsBlocks",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.CreateTable(
                name: "CmsBlockVersions",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    CmsBlockId = table.Column<Guid>(type: "uuid", nullable: false),
                    VersionNumber = table.Column<int>(type: "integer", nullable: false),
                    TitleVi = table.Column<string>(type: "text", nullable: false),
                    TitleEn = table.Column<string>(type: "text", nullable: false),
                    BodyVi = table.Column<string>(type: "text", nullable: false),
                    BodyEn = table.Column<string>(type: "text", nullable: false),
                    IsPublished = table.Column<bool>(type: "boolean", nullable: false),
                    EffectiveAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    EditedByUserId = table.Column<string>(type: "text", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CmsBlockVersions", x => x.Id);
                    table.ForeignKey(
                        name: "FK_CmsBlockVersions_CmsBlocks_CmsBlockId",
                        column: x => x.CmsBlockId,
                        principalTable: "CmsBlocks",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.Sql("""
                INSERT INTO "CmsBlockVersions" ("Id", "CmsBlockId", "VersionNumber", "TitleVi", "TitleEn", "BodyVi", "BodyEn", "IsPublished", "EffectiveAtUtc", "CreatedAtUtc", "EditedByUserId")
                SELECT "Id", "Id", 1, "TitleVi", "TitleEn", "BodyVi", "BodyEn", "IsPublished", CASE WHEN "IsPublished" THEN "UpdatedAtUtc" ELSE NULL END,
                    "UpdatedAtUtc", COALESCE("UpdatedByUserId", '') FROM "CmsBlocks";
                UPDATE "CmsBlocks" SET "CurrentVersionNumber" = 1, "PublishedVersionNumber" = CASE WHEN "IsPublished" THEN 1 ELSE 0 END;
                """);
            migrationBuilder.CreateIndex(
                name: "IX_CmsBlockVersions_CmsBlockId_VersionNumber",
                table: "CmsBlockVersions",
                columns: new[] { "CmsBlockId", "VersionNumber" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "CmsBlockVersions");

            migrationBuilder.DropColumn(
                name: "RequestFingerprint",
                table: "Orders");

            migrationBuilder.DropColumn(
                name: "CurrentVersionNumber",
                table: "CmsBlocks");

            migrationBuilder.DropColumn(
                name: "PublishedVersionNumber",
                table: "CmsBlocks");
        }
    }
}
