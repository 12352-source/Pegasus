using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sls.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AchRetries : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "RetryNote",
                table: "AchEntries",
                type: "nvarchar(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "RetryOfAchEntryId",
                table: "AchEntries",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "RetryProblem",
                table: "AchEntries",
                type: "nvarchar(300)",
                maxLength: 300,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "RetryRequestedByUserId",
                table: "AchEntries",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "RetryRequestedDate",
                table: "AchEntries",
                type: "date",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_AchEntries_RetryOfAchEntryId",
                table: "AchEntries",
                column: "RetryOfAchEntryId",
                unique: true,
                filter: "[RetryOfAchEntryId] IS NOT NULL");

            migrationBuilder.AddForeignKey(
                name: "FK_AchEntries_AchEntries_RetryOfAchEntryId",
                table: "AchEntries",
                column: "RetryOfAchEntryId",
                principalTable: "AchEntries",
                principalColumn: "AchEntryId",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_AchEntries_AchEntries_RetryOfAchEntryId",
                table: "AchEntries");

            migrationBuilder.DropIndex(
                name: "IX_AchEntries_RetryOfAchEntryId",
                table: "AchEntries");

            migrationBuilder.DropColumn(
                name: "RetryNote",
                table: "AchEntries");

            migrationBuilder.DropColumn(
                name: "RetryOfAchEntryId",
                table: "AchEntries");

            migrationBuilder.DropColumn(
                name: "RetryProblem",
                table: "AchEntries");

            migrationBuilder.DropColumn(
                name: "RetryRequestedByUserId",
                table: "AchEntries");

            migrationBuilder.DropColumn(
                name: "RetryRequestedDate",
                table: "AchEntries");
        }
    }
}
