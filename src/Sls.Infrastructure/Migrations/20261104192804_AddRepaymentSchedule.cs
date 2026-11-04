using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sls.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddRepaymentSchedule : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<decimal>(
                name: "AmountFinanced",
                table: "PaymentTerms",
                type: "decimal(19,2)",
                precision: 19,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "AnnualPercentageRate",
                table: "PaymentTerms",
                type: "decimal(9,6)",
                precision: 9,
                scale: 6,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "DisclosureStatus",
                table: "PaymentTerms",
                type: "varchar(10)",
                unicode: false,
                maxLength: 10,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "FinalPaymentAmount",
                table: "PaymentTerms",
                type: "decimal(19,2)",
                precision: 19,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "FinalPaymentDueDate",
                table: "PaymentTerms",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "FinanceCharge",
                table: "PaymentTerms",
                type: "decimal(19,2)",
                precision: 19,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "NumberOfPaymentsLeft",
                table: "PaymentTerms",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "TotalOfPayments",
                table: "PaymentTerms",
                type: "decimal(19,2)",
                precision: 19,
                scale: 2,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_PaymentTerms_DisclosureStatus",
                table: "PaymentTerms",
                column: "DisclosureStatus",
                filter: "[DisclosureStatus] IS NOT NULL");

            migrationBuilder.AddCheckConstraint(
                name: "CK_PaymentTerm_DisclosureStatus",
                table: "PaymentTerms",
                sql: "[DisclosureStatus] IN ('PENDING', 'SENT')");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_PaymentTerms_DisclosureStatus",
                table: "PaymentTerms");

            migrationBuilder.DropCheckConstraint(
                name: "CK_PaymentTerm_DisclosureStatus",
                table: "PaymentTerms");

            migrationBuilder.DropColumn(
                name: "AmountFinanced",
                table: "PaymentTerms");

            migrationBuilder.DropColumn(
                name: "AnnualPercentageRate",
                table: "PaymentTerms");

            migrationBuilder.DropColumn(
                name: "DisclosureStatus",
                table: "PaymentTerms");

            migrationBuilder.DropColumn(
                name: "FinalPaymentAmount",
                table: "PaymentTerms");

            migrationBuilder.DropColumn(
                name: "FinalPaymentDueDate",
                table: "PaymentTerms");

            migrationBuilder.DropColumn(
                name: "FinanceCharge",
                table: "PaymentTerms");

            migrationBuilder.DropColumn(
                name: "NumberOfPaymentsLeft",
                table: "PaymentTerms");

            migrationBuilder.DropColumn(
                name: "TotalOfPayments",
                table: "PaymentTerms");
        }
    }
}
