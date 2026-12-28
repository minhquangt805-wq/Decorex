using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Decorex.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class _015_P0_5_BoundedCustomChatMultiMedia : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "ProofMediaIdsJson",
                table: "FinishedProductProofs",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "PreviewMediaIdsJson",
                table: "CustomDesignRevisions",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "Quantity",
                table: "CustomDesignRequests",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<string>(
                name: "ReferenceMediaIdsJson",
                table: "CustomDesignRequests",
                type: "text",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "ProofMediaIdsJson",
                table: "FinishedProductProofs");

            migrationBuilder.DropColumn(
                name: "PreviewMediaIdsJson",
                table: "CustomDesignRevisions");

            migrationBuilder.DropColumn(
                name: "Quantity",
                table: "CustomDesignRequests");

            migrationBuilder.DropColumn(
                name: "ReferenceMediaIdsJson",
                table: "CustomDesignRequests");
        }
    }
}
