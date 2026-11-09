using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sls.Infrastructure.Migrations
{
    /// <summary>
    /// Q-29 changed (2026-11-09): interest is kept in dollars and cents, each day's interest rounded half up. Existing
    /// loans are brought onto the new rule before the columns shrink, so each loan's accrued interest still equals its
    /// rounded daily rows less what was paid, and the cash/non-cash check isn't broken by the change.
    /// </summary>
    public partial class InterestInCents : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // 1. Each loan's accrued interest moves by what rounding its daily rows to the cent adds or takes away.
            //    T-SQL ROUND on a decimal rounds half away from zero, i.e. half up for these positive amounts.
            migrationBuilder.Sql("""
                UPDATE l SET l.InterestAccrued = ROUND(l.InterestAccrued + d.Delta, 2)
                FROM Loans l
                JOIN (SELECT LoanId, SUM(ROUND(InterestAmount, 2) - InterestAmount) AS Delta FROM LoanDailyInterest GROUP BY LoanId) d
                    ON d.LoanId = l.LoanId;
                UPDATE Loans SET InterestAccrued = ROUND(InterestAccrued, 2) WHERE InterestAccrued <> ROUND(InterestAccrued, 2);
                UPDATE LoanDailyInterest SET InterestAmount = ROUND(InterestAmount, 2) WHERE InterestAmount <> ROUND(InterestAmount, 2);
                UPDATE AccrualRuns SET TotalInterest = ROUND(TotalInterest, 2) WHERE TotalInterest <> ROUND(TotalInterest, 2);
                UPDATE LoanTransactions SET InterestChange = ROUND(InterestChange, 2) WHERE InterestChange <> ROUND(InterestChange, 2);
                UPDATE LoanBalanceSnapshots SET InterestBalance = ROUND(InterestBalance, 2) WHERE InterestBalance <> ROUND(InterestBalance, 2);
                UPDATE CashNonCashAdvices SET BalanceChange = ROUND(BalanceChange, 2), TransactionTotal = ROUND(TransactionTotal, 2),
                    Difference = ROUND(Difference, 2);
                """);

            // 2. If the end-of-day job has run, one ADJUST journal row per loan explains whatever its interest balance moved
            //    by, measured from its latest snapshot plus its journal rows since, so the next check finds no advice.
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM CashNonCashRuns)
                BEGIN
                    WITH LastSnapshot AS (
                        SELECT s.LoanId, s.InterestBalance, s.LastLoanTransactionId,
                               ROW_NUMBER() OVER (PARTITION BY s.LoanId ORDER BY s.BusinessDate DESC) AS N
                        FROM LoanBalanceSnapshots s),
                    Expected AS (
                        SELECT l.LoanId, l.InterestAccrued,
                               ISNULL(s.InterestBalance, 0)
                                 + ISNULL((SELECT SUM(t.InterestChange) FROM LoanTransactions t
                                           WHERE t.LoanId = l.LoanId AND t.LoanTransactionId > ISNULL(s.LastLoanTransactionId, 0)), 0) AS Explained
                        FROM Loans l
                        LEFT JOIN LastSnapshot s ON s.LoanId = l.LoanId AND s.N = 1)
                    INSERT INTO LoanTransactions (LoanId, TransactionType, PrincipalChange, InterestChange, LateFeeChange, EffectiveDate, Note,
                                                  CreatedAtUtc, CreatedByUserId, UpdatedAtUtc, UpdatedByUserId)
                    SELECT LoanId, 'ADJUST', 0, InterestAccrued - Explained, 0, CAST(SYSUTCDATETIME() AS date),
                           N'Interest rounded to the cent each day (Q-29, 2026-11-09)', SYSUTCDATETIME(), 1, SYSUTCDATETIME(), 1
                    FROM Expected
                    WHERE InterestAccrued <> Explained;
                END
                """);

            migrationBuilder.AlterColumn<decimal>(
                name: "InterestChange",
                table: "LoanTransactions",
                type: "decimal(19,2)",
                precision: 19,
                scale: 2,
                nullable: false,
                oldClrType: typeof(decimal),
                oldType: "decimal(19,6)",
                oldPrecision: 19,
                oldScale: 6);

            migrationBuilder.AlterColumn<decimal>(
                name: "InterestAccrued",
                table: "Loans",
                type: "decimal(19,2)",
                precision: 19,
                scale: 2,
                nullable: false,
                oldClrType: typeof(decimal),
                oldType: "decimal(19,6)",
                oldPrecision: 19,
                oldScale: 6);

            migrationBuilder.AlterColumn<decimal>(
                name: "InterestAmount",
                table: "LoanDailyInterest",
                type: "decimal(19,2)",
                precision: 19,
                scale: 2,
                nullable: false,
                oldClrType: typeof(decimal),
                oldType: "decimal(19,6)",
                oldPrecision: 19,
                oldScale: 6);

            migrationBuilder.AlterColumn<decimal>(
                name: "InterestBalance",
                table: "LoanBalanceSnapshots",
                type: "decimal(19,2)",
                precision: 19,
                scale: 2,
                nullable: false,
                oldClrType: typeof(decimal),
                oldType: "decimal(19,6)",
                oldPrecision: 19,
                oldScale: 6);

            migrationBuilder.AlterColumn<decimal>(
                name: "TransactionTotal",
                table: "CashNonCashAdvices",
                type: "decimal(19,2)",
                precision: 19,
                scale: 2,
                nullable: false,
                oldClrType: typeof(decimal),
                oldType: "decimal(19,6)",
                oldPrecision: 19,
                oldScale: 6);

            migrationBuilder.AlterColumn<decimal>(
                name: "Difference",
                table: "CashNonCashAdvices",
                type: "decimal(19,2)",
                precision: 19,
                scale: 2,
                nullable: false,
                oldClrType: typeof(decimal),
                oldType: "decimal(19,6)",
                oldPrecision: 19,
                oldScale: 6);

            migrationBuilder.AlterColumn<decimal>(
                name: "BalanceChange",
                table: "CashNonCashAdvices",
                type: "decimal(19,2)",
                precision: 19,
                scale: 2,
                nullable: false,
                oldClrType: typeof(decimal),
                oldType: "decimal(19,6)",
                oldPrecision: 19,
                oldScale: 6);

            migrationBuilder.AlterColumn<decimal>(
                name: "TotalInterest",
                table: "AccrualRuns",
                type: "decimal(19,2)",
                precision: 19,
                scale: 2,
                nullable: false,
                oldClrType: typeof(decimal),
                oldType: "decimal(19,6)",
                oldPrecision: 19,
                oldScale: 6);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<decimal>(
                name: "InterestChange",
                table: "LoanTransactions",
                type: "decimal(19,6)",
                precision: 19,
                scale: 6,
                nullable: false,
                oldClrType: typeof(decimal),
                oldType: "decimal(19,2)",
                oldPrecision: 19,
                oldScale: 2);

            migrationBuilder.AlterColumn<decimal>(
                name: "InterestAccrued",
                table: "Loans",
                type: "decimal(19,6)",
                precision: 19,
                scale: 6,
                nullable: false,
                oldClrType: typeof(decimal),
                oldType: "decimal(19,2)",
                oldPrecision: 19,
                oldScale: 2);

            migrationBuilder.AlterColumn<decimal>(
                name: "InterestAmount",
                table: "LoanDailyInterest",
                type: "decimal(19,6)",
                precision: 19,
                scale: 6,
                nullable: false,
                oldClrType: typeof(decimal),
                oldType: "decimal(19,2)",
                oldPrecision: 19,
                oldScale: 2);

            migrationBuilder.AlterColumn<decimal>(
                name: "InterestBalance",
                table: "LoanBalanceSnapshots",
                type: "decimal(19,6)",
                precision: 19,
                scale: 6,
                nullable: false,
                oldClrType: typeof(decimal),
                oldType: "decimal(19,2)",
                oldPrecision: 19,
                oldScale: 2);

            migrationBuilder.AlterColumn<decimal>(
                name: "TransactionTotal",
                table: "CashNonCashAdvices",
                type: "decimal(19,6)",
                precision: 19,
                scale: 6,
                nullable: false,
                oldClrType: typeof(decimal),
                oldType: "decimal(19,2)",
                oldPrecision: 19,
                oldScale: 2);

            migrationBuilder.AlterColumn<decimal>(
                name: "Difference",
                table: "CashNonCashAdvices",
                type: "decimal(19,6)",
                precision: 19,
                scale: 6,
                nullable: false,
                oldClrType: typeof(decimal),
                oldType: "decimal(19,2)",
                oldPrecision: 19,
                oldScale: 2);

            migrationBuilder.AlterColumn<decimal>(
                name: "BalanceChange",
                table: "CashNonCashAdvices",
                type: "decimal(19,6)",
                precision: 19,
                scale: 6,
                nullable: false,
                oldClrType: typeof(decimal),
                oldType: "decimal(19,2)",
                oldPrecision: 19,
                oldScale: 2);

            migrationBuilder.AlterColumn<decimal>(
                name: "TotalInterest",
                table: "AccrualRuns",
                type: "decimal(19,6)",
                precision: 19,
                scale: 6,
                nullable: false,
                oldClrType: typeof(decimal),
                oldType: "decimal(19,2)",
                oldPrecision: 19,
                oldScale: 2);
        }
    }
}
