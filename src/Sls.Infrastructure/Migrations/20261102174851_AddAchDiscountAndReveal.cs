using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sls.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddAchDiscountAndReveal : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_AuditLog_Action",
                table: "AuditLog");

            migrationBuilder.AddColumn<decimal>(
                name: "AchRateDiscountApplied",
                table: "Loans",
                type: "decimal(9,6)",
                precision: 9,
                scale: 6,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddCheckConstraint(
                name: "CK_Loan_AchRateDiscountApplied",
                table: "Loans",
                sql: "[AchRateDiscountApplied] >= 0");

            migrationBuilder.AddCheckConstraint(
                name: "CK_AuditLog_Action",
                table: "AuditLog",
                sql: "[Action] IN ('I', 'U', 'D', 'V')");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_Loan_AchRateDiscountApplied",
                table: "Loans");

            migrationBuilder.DropCheckConstraint(
                name: "CK_AuditLog_Action",
                table: "AuditLog");

            migrationBuilder.DropColumn(
                name: "AchRateDiscountApplied",
                table: "Loans");

            migrationBuilder.AddCheckConstraint(
                name: "CK_AuditLog_Action",
                table: "AuditLog",
                sql: "[Action] IN ('I', 'U', 'D')");
        }
    }
}
