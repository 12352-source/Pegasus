using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sls.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class LoanFees : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_LoanTransaction_TransactionType",
                table: "LoanTransactions");

            migrationBuilder.AddColumn<int>(
                name: "LoanFeeId",
                table: "LoanTransactions",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "ReturnedFeeChange",
                table: "LoanTransactions",
                type: "decimal(19,2)",
                precision: 19,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "SkipTraceFeeChange",
                table: "LoanTransactions",
                type: "decimal(19,2)",
                precision: 19,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "ReturnedFeeAssessed",
                table: "Loans",
                type: "decimal(19,2)",
                precision: 19,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "ReturnedFeePaid",
                table: "Loans",
                type: "decimal(19,2)",
                precision: 19,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "ReturnedFeeWaived",
                table: "Loans",
                type: "decimal(19,2)",
                precision: 19,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "SkipTraceFeeAssessed",
                table: "Loans",
                type: "decimal(19,2)",
                precision: 19,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "SkipTraceFeePaid",
                table: "Loans",
                type: "decimal(19,2)",
                precision: 19,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "SkipTraceFeeWaived",
                table: "Loans",
                type: "decimal(19,2)",
                precision: 19,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "ReturnedPaymentFeeAmount",
                table: "LoanPrograms",
                type: "decimal(19,2)",
                precision: 19,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<bool>(
                name: "ReturnedPaymentFeeEnabled",
                table: "LoanPrograms",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<decimal>(
                name: "ReturnedPaymentFeeMaximum",
                table: "LoanPrograms",
                type: "decimal(19,2)",
                precision: 19,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "SkipTraceFeeAmount",
                table: "LoanPrograms",
                type: "decimal(19,2)",
                precision: 19,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<bool>(
                name: "SkipTraceFeeEnabled",
                table: "LoanPrograms",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<decimal>(
                name: "SkipTraceFeeMaximum",
                table: "LoanPrograms",
                type: "decimal(19,2)",
                precision: 19,
                scale: 2,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "LoanFees",
                columns: table => new
                {
                    LoanFeeId = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    LoanId = table.Column<int>(type: "int", nullable: false),
                    FeeTypeCode = table.Column<string>(type: "varchar(10)", unicode: false, maxLength: 10, nullable: false),
                    Amount = table.Column<decimal>(type: "decimal(19,2)", precision: 19, scale: 2, nullable: false),
                    EffectiveDate = table.Column<DateOnly>(type: "date", nullable: false),
                    PaymentId = table.Column<int>(type: "int", nullable: true),
                    Reason = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: false),
                    WaivedAmount = table.Column<decimal>(type: "decimal(19,2)", precision: 19, scale: 2, nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedByUserId = table.Column<int>(type: "int", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedByUserId = table.Column<int>(type: "int", nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LoanFees", x => x.LoanFeeId);
                    table.CheckConstraint("CK_LoanFee_FeeTypeCode", "[FeeTypeCode] IN ('RETURNED', 'SKIPTRACE')");
                    table.CheckConstraint("CK_LoanFee_LoanFeeAmount", "[Amount] > 0 AND [WaivedAmount] >= 0 AND [WaivedAmount] <= [Amount]");
                    table.ForeignKey(
                        name: "FK_LoanFees_AppUsers_CreatedByUserId",
                        column: x => x.CreatedByUserId,
                        principalTable: "AppUsers",
                        principalColumn: "UserId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_LoanFees_AppUsers_UpdatedByUserId",
                        column: x => x.UpdatedByUserId,
                        principalTable: "AppUsers",
                        principalColumn: "UserId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_LoanFees_Loans_LoanId",
                        column: x => x.LoanId,
                        principalTable: "Loans",
                        principalColumn: "LoanId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_LoanFees_Payments_PaymentId",
                        column: x => x.PaymentId,
                        principalTable: "Payments",
                        principalColumn: "PaymentId",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_LoanTransactions_LoanFeeId",
                table: "LoanTransactions",
                column: "LoanFeeId");

            migrationBuilder.AddCheckConstraint(
                name: "CK_LoanTransaction_TransactionType",
                table: "LoanTransactions",
                sql: "[TransactionType] IN ('LOAD', 'PAYMENT', 'REVERSAL', 'INTEREST', 'RECALC', 'LATEFEE', 'FEEWAIVE', 'ADJUST', 'FEE')");

            migrationBuilder.AddCheckConstraint(
                name: "CK_LoanProgram_ReturnedPaymentFeeRange",
                table: "LoanPrograms",
                sql: "[ReturnedPaymentFeeAmount] >= 0 AND ([ReturnedPaymentFeeMaximum] IS NULL OR [ReturnedPaymentFeeMaximum] >= [ReturnedPaymentFeeAmount])");

            migrationBuilder.AddCheckConstraint(
                name: "CK_LoanProgram_SkipTraceFeeRange",
                table: "LoanPrograms",
                sql: "[SkipTraceFeeAmount] >= 0 AND ([SkipTraceFeeMaximum] IS NULL OR [SkipTraceFeeMaximum] >= [SkipTraceFeeAmount])");

            migrationBuilder.CreateIndex(
                name: "IX_LoanFees_CreatedByUserId",
                table: "LoanFees",
                column: "CreatedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_LoanFees_LoanId",
                table: "LoanFees",
                column: "LoanId");

            migrationBuilder.CreateIndex(
                name: "IX_LoanFees_PaymentId",
                table: "LoanFees",
                column: "PaymentId",
                unique: true,
                filter: "[PaymentId] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_LoanFees_UpdatedByUserId",
                table: "LoanFees",
                column: "UpdatedByUserId");

            migrationBuilder.AddForeignKey(
                name: "FK_LoanTransactions_LoanFees_LoanFeeId",
                table: "LoanTransactions",
                column: "LoanFeeId",
                principalTable: "LoanFees",
                principalColumn: "LoanFeeId",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_LoanTransactions_LoanFees_LoanFeeId",
                table: "LoanTransactions");

            migrationBuilder.DropTable(
                name: "LoanFees");

            migrationBuilder.DropIndex(
                name: "IX_LoanTransactions_LoanFeeId",
                table: "LoanTransactions");

            migrationBuilder.DropCheckConstraint(
                name: "CK_LoanTransaction_TransactionType",
                table: "LoanTransactions");

            migrationBuilder.DropCheckConstraint(
                name: "CK_LoanProgram_ReturnedPaymentFeeRange",
                table: "LoanPrograms");

            migrationBuilder.DropCheckConstraint(
                name: "CK_LoanProgram_SkipTraceFeeRange",
                table: "LoanPrograms");

            migrationBuilder.DropColumn(
                name: "LoanFeeId",
                table: "LoanTransactions");

            migrationBuilder.DropColumn(
                name: "ReturnedFeeChange",
                table: "LoanTransactions");

            migrationBuilder.DropColumn(
                name: "SkipTraceFeeChange",
                table: "LoanTransactions");

            migrationBuilder.DropColumn(
                name: "ReturnedFeeAssessed",
                table: "Loans");

            migrationBuilder.DropColumn(
                name: "ReturnedFeePaid",
                table: "Loans");

            migrationBuilder.DropColumn(
                name: "ReturnedFeeWaived",
                table: "Loans");

            migrationBuilder.DropColumn(
                name: "SkipTraceFeeAssessed",
                table: "Loans");

            migrationBuilder.DropColumn(
                name: "SkipTraceFeePaid",
                table: "Loans");

            migrationBuilder.DropColumn(
                name: "SkipTraceFeeWaived",
                table: "Loans");

            migrationBuilder.DropColumn(
                name: "ReturnedPaymentFeeAmount",
                table: "LoanPrograms");

            migrationBuilder.DropColumn(
                name: "ReturnedPaymentFeeEnabled",
                table: "LoanPrograms");

            migrationBuilder.DropColumn(
                name: "ReturnedPaymentFeeMaximum",
                table: "LoanPrograms");

            migrationBuilder.DropColumn(
                name: "SkipTraceFeeAmount",
                table: "LoanPrograms");

            migrationBuilder.DropColumn(
                name: "SkipTraceFeeEnabled",
                table: "LoanPrograms");

            migrationBuilder.DropColumn(
                name: "SkipTraceFeeMaximum",
                table: "LoanPrograms");

            migrationBuilder.AddCheckConstraint(
                name: "CK_LoanTransaction_TransactionType",
                table: "LoanTransactions",
                sql: "[TransactionType] IN ('LOAD', 'PAYMENT', 'REVERSAL', 'INTEREST', 'RECALC', 'LATEFEE', 'FEEWAIVE', 'ADJUST')");
        }
    }
}
