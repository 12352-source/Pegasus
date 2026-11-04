using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sls.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddJournalAndCashNonCash : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // The end-of-day job reads every balance and the journal as one consistent picture (docs/09-reports.md).
            // ALTER DATABASE can't run inside the migration's transaction.
            migrationBuilder.Sql("ALTER DATABASE CURRENT SET ALLOW_SNAPSHOT_ISOLATION ON;", suppressTransaction: true);

            migrationBuilder.CreateTable(
                name: "CashNonCashRuns",
                columns: table => new
                {
                    CashNonCashRunId = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    BusinessDate = table.Column<DateOnly>(type: "date", nullable: false),
                    PreviousBusinessDate = table.Column<DateOnly>(type: "date", nullable: true),
                    CutoffAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    LastLoanTransactionId = table.Column<long>(type: "bigint", nullable: false),
                    StartedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CompletedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    IsBaseline = table.Column<bool>(type: "bit", nullable: false),
                    LoanCount = table.Column<int>(type: "int", nullable: false),
                    AdviceCount = table.Column<int>(type: "int", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedByUserId = table.Column<int>(type: "int", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedByUserId = table.Column<int>(type: "int", nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CashNonCashRuns", x => x.CashNonCashRunId);
                    table.ForeignKey(
                        name: "FK_CashNonCashRuns_AppUsers_CreatedByUserId",
                        column: x => x.CreatedByUserId,
                        principalTable: "AppUsers",
                        principalColumn: "UserId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_CashNonCashRuns_AppUsers_UpdatedByUserId",
                        column: x => x.UpdatedByUserId,
                        principalTable: "AppUsers",
                        principalColumn: "UserId",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "LoanBalanceSnapshots",
                columns: table => new
                {
                    BusinessDate = table.Column<DateOnly>(type: "date", nullable: false),
                    LoanId = table.Column<int>(type: "int", nullable: false),
                    LenderId = table.Column<int>(type: "int", nullable: false),
                    PrincipalBalance = table.Column<decimal>(type: "decimal(19,2)", precision: 19, scale: 2, nullable: false),
                    InterestBalance = table.Column<decimal>(type: "decimal(19,6)", precision: 19, scale: 6, nullable: false),
                    LateFeeBalance = table.Column<decimal>(type: "decimal(19,2)", precision: 19, scale: 2, nullable: false),
                    LastLoanTransactionId = table.Column<long>(type: "bigint", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedByUserId = table.Column<int>(type: "int", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedByUserId = table.Column<int>(type: "int", nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LoanBalanceSnapshots", x => new { x.BusinessDate, x.LoanId });
                    table.ForeignKey(
                        name: "FK_LoanBalanceSnapshots_AppUsers_CreatedByUserId",
                        column: x => x.CreatedByUserId,
                        principalTable: "AppUsers",
                        principalColumn: "UserId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_LoanBalanceSnapshots_AppUsers_UpdatedByUserId",
                        column: x => x.UpdatedByUserId,
                        principalTable: "AppUsers",
                        principalColumn: "UserId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_LoanBalanceSnapshots_Lenders_LenderId",
                        column: x => x.LenderId,
                        principalTable: "Lenders",
                        principalColumn: "LenderId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_LoanBalanceSnapshots_Loans_LoanId",
                        column: x => x.LoanId,
                        principalTable: "Loans",
                        principalColumn: "LoanId",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "LoanTransactions",
                columns: table => new
                {
                    LoanTransactionId = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    LoanId = table.Column<int>(type: "int", nullable: false),
                    TransactionType = table.Column<string>(type: "varchar(10)", unicode: false, maxLength: 10, nullable: false),
                    PrincipalChange = table.Column<decimal>(type: "decimal(19,2)", precision: 19, scale: 2, nullable: false),
                    InterestChange = table.Column<decimal>(type: "decimal(19,6)", precision: 19, scale: 6, nullable: false),
                    LateFeeChange = table.Column<decimal>(type: "decimal(19,2)", precision: 19, scale: 2, nullable: false),
                    EffectiveDate = table.Column<DateOnly>(type: "date", nullable: false),
                    PaymentId = table.Column<int>(type: "int", nullable: true),
                    AccrualRunId = table.Column<int>(type: "int", nullable: true),
                    LoanDelinquencyActionId = table.Column<int>(type: "int", nullable: true),
                    Note = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedByUserId = table.Column<int>(type: "int", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedByUserId = table.Column<int>(type: "int", nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LoanTransactions", x => x.LoanTransactionId);
                    table.CheckConstraint("CK_LoanTransaction_TransactionType", "[TransactionType] IN ('LOAD', 'PAYMENT', 'REVERSAL', 'INTEREST', 'RECALC', 'LATEFEE', 'FEEWAIVE', 'ADJUST')");
                    table.ForeignKey(
                        name: "FK_LoanTransactions_AccrualRuns_AccrualRunId",
                        column: x => x.AccrualRunId,
                        principalTable: "AccrualRuns",
                        principalColumn: "AccrualRunId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_LoanTransactions_AppUsers_CreatedByUserId",
                        column: x => x.CreatedByUserId,
                        principalTable: "AppUsers",
                        principalColumn: "UserId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_LoanTransactions_AppUsers_UpdatedByUserId",
                        column: x => x.UpdatedByUserId,
                        principalTable: "AppUsers",
                        principalColumn: "UserId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_LoanTransactions_LoanDelinquencyActions_LoanDelinquencyActionId",
                        column: x => x.LoanDelinquencyActionId,
                        principalTable: "LoanDelinquencyActions",
                        principalColumn: "LoanDelinquencyActionId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_LoanTransactions_Loans_LoanId",
                        column: x => x.LoanId,
                        principalTable: "Loans",
                        principalColumn: "LoanId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_LoanTransactions_Payments_PaymentId",
                        column: x => x.PaymentId,
                        principalTable: "Payments",
                        principalColumn: "PaymentId",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "SystemSettings",
                columns: table => new
                {
                    SettingKey = table.Column<string>(type: "varchar(50)", unicode: false, maxLength: 50, nullable: false),
                    Value = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedByUserId = table.Column<int>(type: "int", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedByUserId = table.Column<int>(type: "int", nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SystemSettings", x => x.SettingKey);
                    table.ForeignKey(
                        name: "FK_SystemSettings_AppUsers_CreatedByUserId",
                        column: x => x.CreatedByUserId,
                        principalTable: "AppUsers",
                        principalColumn: "UserId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_SystemSettings_AppUsers_UpdatedByUserId",
                        column: x => x.UpdatedByUserId,
                        principalTable: "AppUsers",
                        principalColumn: "UserId",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "CashNonCashAdvices",
                columns: table => new
                {
                    CashNonCashAdviceId = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    CashNonCashRunId = table.Column<int>(type: "int", nullable: false),
                    LoanId = table.Column<int>(type: "int", nullable: false),
                    LenderId = table.Column<int>(type: "int", nullable: false),
                    Balance = table.Column<string>(type: "varchar(10)", unicode: false, maxLength: 10, nullable: false),
                    AdviceType = table.Column<string>(type: "varchar(20)", unicode: false, maxLength: 20, nullable: false),
                    BalanceChange = table.Column<decimal>(type: "decimal(19,6)", precision: 19, scale: 6, nullable: false),
                    TransactionTotal = table.Column<decimal>(type: "decimal(19,6)", precision: 19, scale: 6, nullable: false),
                    Difference = table.Column<decimal>(type: "decimal(19,6)", precision: 19, scale: 6, nullable: false),
                    Status = table.Column<string>(type: "varchar(10)", unicode: false, maxLength: 10, nullable: false),
                    ReviewNote = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    ReviewedByUserId = table.Column<int>(type: "int", nullable: true),
                    ReviewedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedByUserId = table.Column<int>(type: "int", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedByUserId = table.Column<int>(type: "int", nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CashNonCashAdvices", x => x.CashNonCashAdviceId);
                    table.CheckConstraint("CK_CashNonCashAdvice_AdviceType", "[AdviceType] IN ('NO_TRANSACTION', 'NO_BALANCE_CHANGE', 'AMOUNT_DIFFERS')");
                    table.CheckConstraint("CK_CashNonCashAdvice_Balance", "[Balance] IN ('PRINCIPAL', 'INTEREST', 'LATEFEE')");
                    table.CheckConstraint("CK_CashNonCashAdvice_Status", "[Status] IN ('OPEN', 'REVIEWED')");
                    table.ForeignKey(
                        name: "FK_CashNonCashAdvices_AppUsers_CreatedByUserId",
                        column: x => x.CreatedByUserId,
                        principalTable: "AppUsers",
                        principalColumn: "UserId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_CashNonCashAdvices_AppUsers_ReviewedByUserId",
                        column: x => x.ReviewedByUserId,
                        principalTable: "AppUsers",
                        principalColumn: "UserId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_CashNonCashAdvices_AppUsers_UpdatedByUserId",
                        column: x => x.UpdatedByUserId,
                        principalTable: "AppUsers",
                        principalColumn: "UserId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_CashNonCashAdvices_CashNonCashRuns_CashNonCashRunId",
                        column: x => x.CashNonCashRunId,
                        principalTable: "CashNonCashRuns",
                        principalColumn: "CashNonCashRunId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_CashNonCashAdvices_Lenders_LenderId",
                        column: x => x.LenderId,
                        principalTable: "Lenders",
                        principalColumn: "LenderId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_CashNonCashAdvices_Loans_LoanId",
                        column: x => x.LoanId,
                        principalTable: "Loans",
                        principalColumn: "LoanId",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_CashNonCashAdvices_CashNonCashRunId",
                table: "CashNonCashAdvices",
                column: "CashNonCashRunId");

            migrationBuilder.CreateIndex(
                name: "IX_CashNonCashAdvices_CreatedByUserId",
                table: "CashNonCashAdvices",
                column: "CreatedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_CashNonCashAdvices_LenderId",
                table: "CashNonCashAdvices",
                column: "LenderId");

            migrationBuilder.CreateIndex(
                name: "IX_CashNonCashAdvices_LoanId",
                table: "CashNonCashAdvices",
                column: "LoanId");

            migrationBuilder.CreateIndex(
                name: "IX_CashNonCashAdvices_ReviewedByUserId",
                table: "CashNonCashAdvices",
                column: "ReviewedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_CashNonCashAdvices_Status",
                table: "CashNonCashAdvices",
                column: "Status");

            migrationBuilder.CreateIndex(
                name: "IX_CashNonCashAdvices_UpdatedByUserId",
                table: "CashNonCashAdvices",
                column: "UpdatedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_CashNonCashRuns_BusinessDate",
                table: "CashNonCashRuns",
                column: "BusinessDate",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_CashNonCashRuns_CreatedByUserId",
                table: "CashNonCashRuns",
                column: "CreatedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_CashNonCashRuns_UpdatedByUserId",
                table: "CashNonCashRuns",
                column: "UpdatedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_LoanBalanceSnapshots_BusinessDate_LenderId",
                table: "LoanBalanceSnapshots",
                columns: new[] { "BusinessDate", "LenderId" });

            migrationBuilder.CreateIndex(
                name: "IX_LoanBalanceSnapshots_CreatedByUserId",
                table: "LoanBalanceSnapshots",
                column: "CreatedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_LoanBalanceSnapshots_LenderId",
                table: "LoanBalanceSnapshots",
                column: "LenderId");

            migrationBuilder.CreateIndex(
                name: "IX_LoanBalanceSnapshots_LoanId",
                table: "LoanBalanceSnapshots",
                column: "LoanId");

            migrationBuilder.CreateIndex(
                name: "IX_LoanBalanceSnapshots_UpdatedByUserId",
                table: "LoanBalanceSnapshots",
                column: "UpdatedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_LoanTransactions_AccrualRunId",
                table: "LoanTransactions",
                column: "AccrualRunId");

            migrationBuilder.CreateIndex(
                name: "IX_LoanTransactions_CreatedByUserId",
                table: "LoanTransactions",
                column: "CreatedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_LoanTransactions_LoanDelinquencyActionId",
                table: "LoanTransactions",
                column: "LoanDelinquencyActionId");

            migrationBuilder.CreateIndex(
                name: "IX_LoanTransactions_LoanId",
                table: "LoanTransactions",
                column: "LoanId");

            migrationBuilder.CreateIndex(
                name: "IX_LoanTransactions_PaymentId",
                table: "LoanTransactions",
                column: "PaymentId");

            migrationBuilder.CreateIndex(
                name: "IX_LoanTransactions_UpdatedByUserId",
                table: "LoanTransactions",
                column: "UpdatedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_SystemSettings_CreatedByUserId",
                table: "SystemSettings",
                column: "CreatedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_SystemSettings_UpdatedByUserId",
                table: "SystemSettings",
                column: "UpdatedByUserId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "CashNonCashAdvices");

            migrationBuilder.DropTable(
                name: "LoanBalanceSnapshots");

            migrationBuilder.DropTable(
                name: "LoanTransactions");

            migrationBuilder.DropTable(
                name: "SystemSettings");

            migrationBuilder.DropTable(
                name: "CashNonCashRuns");
        }
    }
}
