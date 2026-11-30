using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sls.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class ForgivenessFoundations : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "IsForgiveness",
                table: "PaymentApplicationCodes",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<DateOnly>(
                name: "AcademicPeriodEnd",
                table: "Loans",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "AcademicPeriodStart",
                table: "Loans",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "AcademicPeriodRequired",
                table: "LoanPrograms",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "ForgivenessMethod",
                table: "LoanPrograms",
                type: "varchar(8)",
                unicode: false,
                maxLength: 8,
                nullable: false,
                defaultValue: "NONE");

            migrationBuilder.AddColumn<string>(
                name: "RefundBasis",
                table: "LoanPrograms",
                type: "char(1)",
                unicode: false,
                fixedLength: true,
                maxLength: 1,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "RefundFees",
                table: "LoanPrograms",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "StopPausesTerm",
                table: "LoanPrograms",
                type: "bit",
                nullable: false,
                defaultValue: true);

            migrationBuilder.AddCheckConstraint(
                name: "CK_Loan_AcademicPeriod",
                table: "Loans",
                sql: "[AcademicPeriodEnd] IS NULL OR [AcademicPeriodStart] IS NULL OR [AcademicPeriodEnd] >= [AcademicPeriodStart]");

            migrationBuilder.AddCheckConstraint(
                name: "CK_LoanProgram_ForgivenessMethod",
                table: "LoanPrograms",
                sql: "[ForgivenessMethod] IN ('NONE', 'FIXED', 'PERCENT', 'SERVICE')");

            migrationBuilder.AddCheckConstraint(
                name: "CK_LoanProgram_RefundBasis",
                table: "LoanPrograms",
                sql: "[RefundBasis] IS NULL OR [RefundBasis] IN ('A', 'F')");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_Loan_AcademicPeriod",
                table: "Loans");

            migrationBuilder.DropCheckConstraint(
                name: "CK_LoanProgram_ForgivenessMethod",
                table: "LoanPrograms");

            migrationBuilder.DropCheckConstraint(
                name: "CK_LoanProgram_RefundBasis",
                table: "LoanPrograms");

            migrationBuilder.DropColumn(
                name: "IsForgiveness",
                table: "PaymentApplicationCodes");

            migrationBuilder.DropColumn(
                name: "AcademicPeriodEnd",
                table: "Loans");

            migrationBuilder.DropColumn(
                name: "AcademicPeriodStart",
                table: "Loans");

            migrationBuilder.DropColumn(
                name: "AcademicPeriodRequired",
                table: "LoanPrograms");

            migrationBuilder.DropColumn(
                name: "ForgivenessMethod",
                table: "LoanPrograms");

            migrationBuilder.DropColumn(
                name: "RefundBasis",
                table: "LoanPrograms");

            migrationBuilder.DropColumn(
                name: "RefundFees",
                table: "LoanPrograms");

            migrationBuilder.DropColumn(
                name: "StopPausesTerm",
                table: "LoanPrograms");
        }
    }
}
