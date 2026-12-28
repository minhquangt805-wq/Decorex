using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Decorex.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class _006_Cluster4_ChatAndCustomAmendments : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "ApprovedDesignRevisionId",
                table: "CustomQuotes",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "CustomerLastReadAtUtc",
                table: "CustomDesignRequests",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "PausedForAmendment",
                table: "CustomDesignRequests",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "ProductionStartedAtUtc",
                table: "CustomDesignRequests",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "ReferenceProductId",
                table: "CustomDesignRequests",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "SellerLastReadAtUtc",
                table: "CustomDesignRequests",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "AttachmentMediaIdsJson",
                table: "CustomDesignMessages",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ClientMessageId",
                table: "CustomDesignMessages",
                type: "text",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "CustomChangeProposals",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    CustomRequestId = table.Column<Guid>(type: "uuid", nullable: false),
                    VersionNumber = table.Column<int>(type: "integer", nullable: false),
                    Summary = table.Column<string>(type: "text", nullable: false),
                    PriceDeltaVnd = table.Column<long>(type: "bigint", nullable: false),
                    DepositDeltaVnd = table.Column<long>(type: "bigint", nullable: false),
                    NewLeadTimeDays = table.Column<int>(type: "integer", nullable: true),
                    NewTargetDeadline = table.Column<DateOnly>(type: "date", nullable: true),
                    Status = table.Column<int>(type: "integer", nullable: false),
                    ProposedBySellerId = table.Column<string>(type: "text", nullable: false),
                    CustomerNotes = table.Column<string>(type: "text", nullable: true),
                    RespondedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    CustomDesignRequestId = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CustomChangeProposals", x => x.Id);
                    table.ForeignKey(
                        name: "FK_CustomChangeProposals_CustomDesignRequests_CustomDesignRequ~",
                        column: x => x.CustomDesignRequestId,
                        principalTable: "CustomDesignRequests",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "SupportConversations",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    CustomerId = table.Column<string>(type: "text", nullable: false),
                    Status = table.Column<int>(type: "integer", nullable: false),
                    CustomerLastReadAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    SellerLastReadAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    LastMessageAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SupportConversations", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "SupportMessages",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ConversationId = table.Column<Guid>(type: "uuid", nullable: false),
                    SenderUserId = table.Column<string>(type: "text", nullable: false),
                    SenderRole = table.Column<string>(type: "text", nullable: false),
                    Body = table.Column<string>(type: "text", nullable: false),
                    AttachmentMediaIdsJson = table.Column<string>(type: "text", nullable: true),
                    ClientMessageId = table.Column<string>(type: "text", nullable: true),
                    RelatedOrderId = table.Column<Guid>(type: "uuid", nullable: true),
                    RelatedCustomRequestId = table.Column<Guid>(type: "uuid", nullable: true),
                    RelatedAfterSalesCaseId = table.Column<Guid>(type: "uuid", nullable: true),
                    IsFromAiEscalation = table.Column<bool>(type: "boolean", nullable: false),
                    SentAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    SupportConversationId = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SupportMessages", x => x.Id);
                    table.ForeignKey(
                        name: "FK_SupportMessages_SupportConversations_SupportConversationId",
                        column: x => x.SupportConversationId,
                        principalTable: "SupportConversations",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateIndex(
                name: "IX_CustomDesignMessages_CustomRequestId_ClientMessageId",
                table: "CustomDesignMessages",
                columns: new[] { "CustomRequestId", "ClientMessageId" },
                unique: true,
                filter: "\"ClientMessageId\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_CustomChangeProposals_CustomDesignRequestId",
                table: "CustomChangeProposals",
                column: "CustomDesignRequestId");

            migrationBuilder.CreateIndex(
                name: "IX_CustomChangeProposals_CustomRequestId_VersionNumber",
                table: "CustomChangeProposals",
                columns: new[] { "CustomRequestId", "VersionNumber" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_SupportConversations_CustomerId",
                table: "SupportConversations",
                column: "CustomerId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_SupportMessages_ConversationId_ClientMessageId",
                table: "SupportMessages",
                columns: new[] { "ConversationId", "ClientMessageId" },
                unique: true,
                filter: "\"ClientMessageId\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_SupportMessages_ConversationId_SentAtUtc",
                table: "SupportMessages",
                columns: new[] { "ConversationId", "SentAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_SupportMessages_SupportConversationId",
                table: "SupportMessages",
                column: "SupportConversationId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "CustomChangeProposals");

            migrationBuilder.DropTable(
                name: "SupportMessages");

            migrationBuilder.DropTable(
                name: "SupportConversations");

            migrationBuilder.DropIndex(
                name: "IX_CustomDesignMessages_CustomRequestId_ClientMessageId",
                table: "CustomDesignMessages");

            migrationBuilder.DropColumn(
                name: "ApprovedDesignRevisionId",
                table: "CustomQuotes");

            migrationBuilder.DropColumn(
                name: "CustomerLastReadAtUtc",
                table: "CustomDesignRequests");

            migrationBuilder.DropColumn(
                name: "PausedForAmendment",
                table: "CustomDesignRequests");

            migrationBuilder.DropColumn(
                name: "ProductionStartedAtUtc",
                table: "CustomDesignRequests");

            migrationBuilder.DropColumn(
                name: "ReferenceProductId",
                table: "CustomDesignRequests");

            migrationBuilder.DropColumn(
                name: "SellerLastReadAtUtc",
                table: "CustomDesignRequests");

            migrationBuilder.DropColumn(
                name: "AttachmentMediaIdsJson",
                table: "CustomDesignMessages");

            migrationBuilder.DropColumn(
                name: "ClientMessageId",
                table: "CustomDesignMessages");
        }
    }
}
