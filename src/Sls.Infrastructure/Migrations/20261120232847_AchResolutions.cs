using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sls.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AchResolutions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "ResolutionNote",
                table: "AchReturns",
                type: "nvarchar(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ResolvedByUserId",
                table: "AchReturns",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "ResolvedDate",
                table: "AchReturns",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ResolutionNote",
                table: "AchFiles",
                type: "nvarchar(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ResolvedByUserId",
                table: "AchFiles",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "ResolvedDate",
                table: "AchFiles",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ResolutionNote",
                table: "AchEntries",
                type: "nvarchar(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ResolvedByUserId",
                table: "AchEntries",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "ResolvedDate",
                table: "AchEntries",
                type: "date",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "ResolutionNote",
                table: "AchReturns");

            migrationBuilder.DropColumn(
                name: "ResolvedByUserId",
                table: "AchReturns");

            migrationBuilder.DropColumn(
                name: "ResolvedDate",
                table: "AchReturns");

            migrationBuilder.DropColumn(
                name: "ResolutionNote",
                table: "AchFiles");

            migrationBuilder.DropColumn(
                name: "ResolvedByUserId",
                table: "AchFiles");

            migrationBuilder.DropColumn(
                name: "ResolvedDate",
                table: "AchFiles");

            migrationBuilder.DropColumn(
                name: "ResolutionNote",
                table: "AchEntries");

            migrationBuilder.DropColumn(
                name: "ResolvedByUserId",
                table: "AchEntries");

            migrationBuilder.DropColumn(
                name: "ResolvedDate",
                table: "AchEntries");
        }
    }
}
