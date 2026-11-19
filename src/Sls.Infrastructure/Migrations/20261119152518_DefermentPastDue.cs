using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sls.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class DefermentPastDue : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_BillingStatement_PrintStatus",
                table: "BillingStatements");

            migrationBuilder.AddColumn<bool>(
                name: "IsBackDated",
                table: "LoanDeferments",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "IsGrantedWhilePastDue",
                table: "LoanDeferments",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<decimal>(
                name: "LateFeesWaived",
                table: "LoanDeferments",
                type: "decimal(19,2)",
                precision: 19,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddCheckConstraint(
                name: "CK_BillingStatement_PrintStatus",
                table: "BillingStatements",
                sql: "[PrintStatus] IN ('READY', 'PRINTED', 'MAILED', 'HELD', 'REPLACED', 'CANCELLED')");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_BillingStatement_PrintStatus",
                table: "BillingStatements");

            migrationBuilder.DropColumn(
                name: "IsBackDated",
                table: "LoanDeferments");

            migrationBuilder.DropColumn(
                name: "IsGrantedWhilePastDue",
                table: "LoanDeferments");

            migrationBuilder.DropColumn(
                name: "LateFeesWaived",
                table: "LoanDeferments");

            migrationBuilder.AddCheckConstraint(
                name: "CK_BillingStatement_PrintStatus",
                table: "BillingStatements",
                sql: "[PrintStatus] IN ('READY', 'PRINTED', 'MAILED', 'HELD', 'REPLACED')");
        }
    }
}
