using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sls.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class MoveDisclosureTemplateToProgram : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "DisclosureTemplateCode",
                table: "LoanPrograms",
                type: "varchar(20)",
                unicode: false,
                maxLength: 20,
                nullable: true);

            // Keep what's set up: every program starts with its lender's disclosure template (2026-11-17).
            // EXEC: the column was added in this same batch, so a plain UPDATE would fail to compile.
            migrationBuilder.Sql("""
                EXEC(N'UPDATE p SET p.DisclosureTemplateCode = l.DisclosureTemplateCode
                FROM LoanPrograms p JOIN Lenders l ON l.LenderId = p.LenderId
                WHERE l.DisclosureTemplateCode IS NOT NULL')
                """);

            migrationBuilder.DropForeignKey(
                name: "FK_Lenders_CorrespondenceTemplates_DisclosureTemplateCode",
                table: "Lenders");

            migrationBuilder.DropIndex(
                name: "IX_Lenders_DisclosureTemplateCode",
                table: "Lenders");

            migrationBuilder.DropColumn(
                name: "DisclosureTemplateCode",
                table: "Lenders");

            migrationBuilder.CreateIndex(
                name: "IX_LoanPrograms_DisclosureTemplateCode",
                table: "LoanPrograms",
                column: "DisclosureTemplateCode");

            migrationBuilder.AddForeignKey(
                name: "FK_LoanPrograms_CorrespondenceTemplates_DisclosureTemplateCode",
                table: "LoanPrograms",
                column: "DisclosureTemplateCode",
                principalTable: "CorrespondenceTemplates",
                principalColumn: "TemplateCode",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "DisclosureTemplateCode",
                table: "Lenders",
                type: "varchar(20)",
                unicode: false,
                maxLength: 20,
                nullable: true);

            // Going back: a lender gets one of its programs' templates (the first by loan type code); the rest are lost.
            migrationBuilder.Sql("""
                EXEC(N'UPDATE l SET l.DisclosureTemplateCode =
                    (SELECT TOP 1 p.DisclosureTemplateCode FROM LoanPrograms p
                     WHERE p.LenderId = l.LenderId AND p.DisclosureTemplateCode IS NOT NULL ORDER BY p.LoanTypeCode)
                FROM Lenders l')
                """);

            migrationBuilder.DropForeignKey(
                name: "FK_LoanPrograms_CorrespondenceTemplates_DisclosureTemplateCode",
                table: "LoanPrograms");

            migrationBuilder.DropIndex(
                name: "IX_LoanPrograms_DisclosureTemplateCode",
                table: "LoanPrograms");

            migrationBuilder.DropColumn(
                name: "DisclosureTemplateCode",
                table: "LoanPrograms");

            migrationBuilder.CreateIndex(
                name: "IX_Lenders_DisclosureTemplateCode",
                table: "Lenders",
                column: "DisclosureTemplateCode");

            migrationBuilder.AddForeignKey(
                name: "FK_Lenders_CorrespondenceTemplates_DisclosureTemplateCode",
                table: "Lenders",
                column: "DisclosureTemplateCode",
                principalTable: "CorrespondenceTemplates",
                principalColumn: "TemplateCode",
                onDelete: ReferentialAction.Restrict);
        }
    }
}
