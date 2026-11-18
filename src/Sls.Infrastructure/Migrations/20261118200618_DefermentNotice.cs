using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sls.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class DefermentNotice : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "RepaymentNoticeEmailTemplateCode",
                table: "LoanPrograms",
                type: "varchar(20)",
                unicode: false,
                maxLength: 20,
                nullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "Note",
                table: "LoanDeferments",
                type: "nvarchar(2000)",
                maxLength: 2000,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "nvarchar(500)",
                oldMaxLength: 500,
                oldNullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_LoanPrograms_RepaymentNoticeEmailTemplateCode",
                table: "LoanPrograms",
                column: "RepaymentNoticeEmailTemplateCode");

            migrationBuilder.AddForeignKey(
                name: "FK_LoanPrograms_CorrespondenceTemplates_RepaymentNoticeEmailTemplateCode",
                table: "LoanPrograms",
                column: "RepaymentNoticeEmailTemplateCode",
                principalTable: "CorrespondenceTemplates",
                principalColumn: "TemplateCode",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_LoanPrograms_CorrespondenceTemplates_RepaymentNoticeEmailTemplateCode",
                table: "LoanPrograms");

            migrationBuilder.DropIndex(
                name: "IX_LoanPrograms_RepaymentNoticeEmailTemplateCode",
                table: "LoanPrograms");

            migrationBuilder.DropColumn(
                name: "RepaymentNoticeEmailTemplateCode",
                table: "LoanPrograms");

            migrationBuilder.AlterColumn<string>(
                name: "Note",
                table: "LoanDeferments",
                type: "nvarchar(500)",
                maxLength: 500,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "nvarchar(2000)",
                oldMaxLength: 2000,
                oldNullable: true);
        }
    }
}
