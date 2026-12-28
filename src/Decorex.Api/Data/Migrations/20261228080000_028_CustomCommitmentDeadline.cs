using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable
namespace Decorex.Api.Data.Migrations
{
    public partial class _028_CustomCommitmentDeadline : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>("CommitmentSatisfiedAtUtc", "CustomDesignRequests", type: "timestamp with time zone", nullable: true);
            migrationBuilder.AddColumn<DateTimeOffset>("CommittedDeadlineUtc", "CustomDesignRequests", type: "timestamp with time zone", nullable: true);
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn("CommitmentSatisfiedAtUtc", "CustomDesignRequests");
            migrationBuilder.DropColumn("CommittedDeadlineUtc", "CustomDesignRequests");
        }
    }
}
