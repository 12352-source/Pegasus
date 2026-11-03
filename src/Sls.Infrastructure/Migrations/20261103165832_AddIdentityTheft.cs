using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sls.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddIdentityTheft : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateOnly>(
                name: "IdentityTheftClaimedDate",
                table: "People",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "IdentityTheftDecidedByUserId",
                table: "People",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "IdentityTheftDecidedDate",
                table: "People",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "IdentityTheftStatus",
                table: "People",
                type: "varchar(10)",
                unicode: false,
                maxLength: 10,
                nullable: false,
                defaultValue: "NONE");

            migrationBuilder.AddColumn<bool>(
                name: "IdentityTheftAffected",
                table: "LoanParties",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.CreateIndex(
                name: "IX_People_IdentityTheftDecidedByUserId",
                table: "People",
                column: "IdentityTheftDecidedByUserId");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Person_IdentityTheftStatus",
                table: "People",
                sql: "[IdentityTheftStatus] IN ('NONE', 'CLAIMED', 'CONFIRMED', 'NOTUPHELD')");

            migrationBuilder.AddForeignKey(
                name: "FK_People_AppUsers_IdentityTheftDecidedByUserId",
                table: "People",
                column: "IdentityTheftDecidedByUserId",
                principalTable: "AppUsers",
                principalColumn: "UserId",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_People_AppUsers_IdentityTheftDecidedByUserId",
                table: "People");

            migrationBuilder.DropIndex(
                name: "IX_People_IdentityTheftDecidedByUserId",
                table: "People");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Person_IdentityTheftStatus",
                table: "People");

            migrationBuilder.DropColumn(
                name: "IdentityTheftClaimedDate",
                table: "People");

            migrationBuilder.DropColumn(
                name: "IdentityTheftDecidedByUserId",
                table: "People");

            migrationBuilder.DropColumn(
                name: "IdentityTheftDecidedDate",
                table: "People");

            migrationBuilder.DropColumn(
                name: "IdentityTheftStatus",
                table: "People");

            migrationBuilder.DropColumn(
                name: "IdentityTheftAffected",
                table: "LoanParties");
        }
    }
}
