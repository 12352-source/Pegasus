using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sls.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class PaymentFees : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_CashNonCashAdvice_Balance",
                table: "CashNonCashAdvices");

            migrationBuilder.AddColumn<decimal>(
                name: "ReturnedFeeAmount",
                table: "Payments",
                type: "decimal(19,2)",
                precision: 19,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<string>(
                name: "ReversalReason",
                table: "Payments",
                type: "varchar(10)",
                unicode: false,
                maxLength: 10,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "SkipTraceFeeAmount",
                table: "Payments",
                type: "decimal(19,2)",
                precision: 19,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "ReturnedFeeBalance",
                table: "LoanBalanceSnapshots",
                type: "decimal(19,2)",
                precision: 19,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "SkipTraceFeeBalance",
                table: "LoanBalanceSnapshots",
                type: "decimal(19,2)",
                precision: 19,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AlterColumn<decimal>(
                name: "TotalAmount",
                table: "Payments",
                type: "decimal(19,2)",
                precision: 19,
                scale: 2,
                nullable: false,
                computedColumnSql: "[InterestAmount] + [LateFeeAmount] + [ReturnedFeeAmount] + [SkipTraceFeeAmount] + [PrincipalAmount]",
                stored: true,
                oldClrType: typeof(decimal),
                oldType: "decimal(19,2)",
                oldPrecision: 19,
                oldScale: 2,
                oldComputedColumnSql: "[InterestAmount] + [LateFeeAmount] + [PrincipalAmount]",
                oldStored: true);

            migrationBuilder.AddCheckConstraint(
                name: "CK_Payment_ReversalReason",
                table: "Payments",
                sql: "[ReversalReason] IS NULL OR [ReversalReason] IN ('RETURNED', 'ERROR', 'OTHER')");

            migrationBuilder.AddCheckConstraint(
                name: "CK_CashNonCashAdvice_Balance",
                table: "CashNonCashAdvices",
                sql: "[Balance] IN ('PRINCIPAL', 'INTEREST', 'LATEFEE', 'RETURNED', 'SKIPTRACE')");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_Payment_ReversalReason",
                table: "Payments");

            migrationBuilder.DropCheckConstraint(
                name: "CK_CashNonCashAdvice_Balance",
                table: "CashNonCashAdvices");

            migrationBuilder.DropColumn(
                name: "ReturnedFeeAmount",
                table: "Payments");

            migrationBuilder.DropColumn(
                name: "ReversalReason",
                table: "Payments");

            migrationBuilder.DropColumn(
                name: "SkipTraceFeeAmount",
                table: "Payments");

            migrationBuilder.DropColumn(
                name: "ReturnedFeeBalance",
                table: "LoanBalanceSnapshots");

            migrationBuilder.DropColumn(
                name: "SkipTraceFeeBalance",
                table: "LoanBalanceSnapshots");

            migrationBuilder.AlterColumn<decimal>(
                name: "TotalAmount",
                table: "Payments",
                type: "decimal(19,2)",
                precision: 19,
                scale: 2,
                nullable: false,
                computedColumnSql: "[InterestAmount] + [LateFeeAmount] + [PrincipalAmount]",
                stored: true,
                oldClrType: typeof(decimal),
                oldType: "decimal(19,2)",
                oldPrecision: 19,
                oldScale: 2,
                oldComputedColumnSql: "[InterestAmount] + [LateFeeAmount] + [ReturnedFeeAmount] + [SkipTraceFeeAmount] + [PrincipalAmount]",
                oldStored: true);

            migrationBuilder.AddCheckConstraint(
                name: "CK_CashNonCashAdvice_Balance",
                table: "CashNonCashAdvices",
                sql: "[Balance] IN ('PRINCIPAL', 'INTEREST', 'LATEFEE')");
        }
    }
}
