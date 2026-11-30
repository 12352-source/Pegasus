using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sls.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class ForgivenessPosting : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_LoanTransaction_TransactionType",
                table: "LoanTransactions");

            migrationBuilder.AddColumn<bool>(
                name: "IsForgiveness",
                table: "Payments",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "ForgivenessPaymentCode",
                table: "LoanPrograms",
                type: "varchar(10)",
                unicode: false,
                maxLength: 10,
                nullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "CK_LoanTransaction_TransactionType",
                table: "LoanTransactions",
                sql: "[TransactionType] IN ('LOAD', 'PAYMENT', 'REVERSAL', 'INTEREST', 'RECALC', 'LATEFEE', 'FEEWAIVE', 'ADJUST', 'FEE', 'FORGIVE', 'FORGIVEREV')");

            migrationBuilder.CreateIndex(
                name: "IX_LoanPrograms_ForgivenessPaymentCode",
                table: "LoanPrograms",
                column: "ForgivenessPaymentCode");

            migrationBuilder.AddForeignKey(
                name: "FK_LoanPrograms_PaymentApplicationCodes_ForgivenessPaymentCode",
                table: "LoanPrograms",
                column: "ForgivenessPaymentCode",
                principalTable: "PaymentApplicationCodes",
                principalColumn: "ApplicationCode",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_LoanPrograms_PaymentApplicationCodes_ForgivenessPaymentCode",
                table: "LoanPrograms");

            migrationBuilder.DropCheckConstraint(
                name: "CK_LoanTransaction_TransactionType",
                table: "LoanTransactions");

            migrationBuilder.DropIndex(
                name: "IX_LoanPrograms_ForgivenessPaymentCode",
                table: "LoanPrograms");

            migrationBuilder.DropColumn(
                name: "IsForgiveness",
                table: "Payments");

            migrationBuilder.DropColumn(
                name: "ForgivenessPaymentCode",
                table: "LoanPrograms");

            migrationBuilder.AddCheckConstraint(
                name: "CK_LoanTransaction_TransactionType",
                table: "LoanTransactions",
                sql: "[TransactionType] IN ('LOAD', 'PAYMENT', 'REVERSAL', 'INTEREST', 'RECALC', 'LATEFEE', 'FEEWAIVE', 'ADJUST', 'FEE')");
        }
    }
}
