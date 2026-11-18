using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sls.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class DefermentUndo : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "PriorCurrentPaymentTermId",
                table: "LoanDeferments",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "PriorNextPaymentDueDate",
                table: "LoanDeferments",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "PriorPartialPaymentAmount",
                table: "LoanDeferments",
                type: "decimal(19,2)",
                precision: 19,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<string>(
                name: "PriorTermCounts",
                table: "LoanDeferments",
                type: "nvarchar(500)",
                maxLength: 500,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "PriorCurrentPaymentTermId",
                table: "LoanDeferments");

            migrationBuilder.DropColumn(
                name: "PriorNextPaymentDueDate",
                table: "LoanDeferments");

            migrationBuilder.DropColumn(
                name: "PriorPartialPaymentAmount",
                table: "LoanDeferments");

            migrationBuilder.DropColumn(
                name: "PriorTermCounts",
                table: "LoanDeferments");
        }
    }
}
