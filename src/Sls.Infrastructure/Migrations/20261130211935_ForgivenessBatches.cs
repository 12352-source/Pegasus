using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sls.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class ForgivenessBatches : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ForgivenessBatches",
                columns: table => new
                {
                    ForgivenessBatchId = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    LoanTypeCode = table.Column<string>(type: "varchar(10)", unicode: false, maxLength: 10, nullable: false),
                    Method = table.Column<string>(type: "varchar(8)", unicode: false, maxLength: 8, nullable: false),
                    Percent = table.Column<decimal>(type: "decimal(9,6)", precision: 9, scale: 6, nullable: true),
                    AmountPerLoan = table.Column<decimal>(type: "decimal(19,2)", precision: 19, scale: 2, nullable: true),
                    FilterText = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: false),
                    Status = table.Column<string>(type: "varchar(10)", unicode: false, maxLength: 10, nullable: false),
                    LoanCount = table.Column<int>(type: "int", nullable: false),
                    TotalAmount = table.Column<decimal>(type: "decimal(19,2)", precision: 19, scale: 2, nullable: false),
                    Reason = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    SubmittedByUserId = table.Column<int>(type: "int", nullable: true),
                    SubmittedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    PostedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    DiscardedByUserId = table.Column<int>(type: "int", nullable: true),
                    DiscardedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    ReversedByUserId = table.Column<int>(type: "int", nullable: true),
                    ReversedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    ReversalReason = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedByUserId = table.Column<int>(type: "int", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedByUserId = table.Column<int>(type: "int", nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ForgivenessBatches", x => x.ForgivenessBatchId);
                    table.CheckConstraint("CK_ForgivenessBatch_Method", "[Method] IN ('FIXED', 'PERCENT')");
                    table.CheckConstraint("CK_ForgivenessBatch_Status", "[Status] IN ('SAVED', 'SUBMITTED', 'POSTING', 'POSTED', 'REVERSED', 'DISCARDED')");
                    table.CheckConstraint("CK_ForgivenessBatch_Value", "([Method] = 'FIXED' AND [AmountPerLoan] > 0 AND [Percent] IS NULL) OR ([Method] = 'PERCENT' AND [Percent] > 0 AND [Percent] <= 100 AND [AmountPerLoan] IS NULL)");
                    table.ForeignKey(
                        name: "FK_ForgivenessBatches_AppUsers_CreatedByUserId",
                        column: x => x.CreatedByUserId,
                        principalTable: "AppUsers",
                        principalColumn: "UserId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ForgivenessBatches_AppUsers_DiscardedByUserId",
                        column: x => x.DiscardedByUserId,
                        principalTable: "AppUsers",
                        principalColumn: "UserId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ForgivenessBatches_AppUsers_ReversedByUserId",
                        column: x => x.ReversedByUserId,
                        principalTable: "AppUsers",
                        principalColumn: "UserId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ForgivenessBatches_AppUsers_SubmittedByUserId",
                        column: x => x.SubmittedByUserId,
                        principalTable: "AppUsers",
                        principalColumn: "UserId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ForgivenessBatches_AppUsers_UpdatedByUserId",
                        column: x => x.UpdatedByUserId,
                        principalTable: "AppUsers",
                        principalColumn: "UserId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ForgivenessBatches_LoanPrograms_LoanTypeCode",
                        column: x => x.LoanTypeCode,
                        principalTable: "LoanPrograms",
                        principalColumn: "LoanTypeCode",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ForgivenessBatchLoans",
                columns: table => new
                {
                    ForgivenessBatchLoanId = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    ForgivenessBatchId = table.Column<int>(type: "int", nullable: false),
                    LoanId = table.Column<int>(type: "int", nullable: false),
                    BalanceAtSave = table.Column<decimal>(type: "decimal(19,2)", precision: 19, scale: 2, nullable: false),
                    PlannedAmount = table.Column<decimal>(type: "decimal(19,2)", precision: 19, scale: 2, nullable: false),
                    Status = table.Column<string>(type: "varchar(10)", unicode: false, maxLength: 10, nullable: false),
                    SkipReason = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    Note = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    PaymentId = table.Column<int>(type: "int", nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedByUserId = table.Column<int>(type: "int", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedByUserId = table.Column<int>(type: "int", nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ForgivenessBatchLoans", x => x.ForgivenessBatchLoanId);
                    table.CheckConstraint("CK_ForgivenessBatchLoan_PlannedAmount", "[PlannedAmount] >= 0");
                    table.CheckConstraint("CK_ForgivenessBatchLoan_Status", "[Status] IN ('PENDING', 'POSTED', 'SKIPPED', 'REVERSED')");
                    table.ForeignKey(
                        name: "FK_ForgivenessBatchLoans_AppUsers_CreatedByUserId",
                        column: x => x.CreatedByUserId,
                        principalTable: "AppUsers",
                        principalColumn: "UserId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ForgivenessBatchLoans_AppUsers_UpdatedByUserId",
                        column: x => x.UpdatedByUserId,
                        principalTable: "AppUsers",
                        principalColumn: "UserId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ForgivenessBatchLoans_ForgivenessBatches_ForgivenessBatchId",
                        column: x => x.ForgivenessBatchId,
                        principalTable: "ForgivenessBatches",
                        principalColumn: "ForgivenessBatchId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ForgivenessBatchLoans_Loans_LoanId",
                        column: x => x.LoanId,
                        principalTable: "Loans",
                        principalColumn: "LoanId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ForgivenessBatchLoans_Payments_PaymentId",
                        column: x => x.PaymentId,
                        principalTable: "Payments",
                        principalColumn: "PaymentId",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ForgivenessBatches_CreatedByUserId",
                table: "ForgivenessBatches",
                column: "CreatedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_ForgivenessBatches_DiscardedByUserId",
                table: "ForgivenessBatches",
                column: "DiscardedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_ForgivenessBatches_LoanTypeCode",
                table: "ForgivenessBatches",
                column: "LoanTypeCode");

            migrationBuilder.CreateIndex(
                name: "IX_ForgivenessBatches_ReversedByUserId",
                table: "ForgivenessBatches",
                column: "ReversedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_ForgivenessBatches_Status",
                table: "ForgivenessBatches",
                column: "Status");

            migrationBuilder.CreateIndex(
                name: "IX_ForgivenessBatches_SubmittedByUserId",
                table: "ForgivenessBatches",
                column: "SubmittedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_ForgivenessBatches_UpdatedByUserId",
                table: "ForgivenessBatches",
                column: "UpdatedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_ForgivenessBatchLoans_CreatedByUserId",
                table: "ForgivenessBatchLoans",
                column: "CreatedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_ForgivenessBatchLoans_ForgivenessBatchId_LoanId",
                table: "ForgivenessBatchLoans",
                columns: new[] { "ForgivenessBatchId", "LoanId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ForgivenessBatchLoans_LoanId",
                table: "ForgivenessBatchLoans",
                column: "LoanId");

            migrationBuilder.CreateIndex(
                name: "IX_ForgivenessBatchLoans_PaymentId",
                table: "ForgivenessBatchLoans",
                column: "PaymentId");

            migrationBuilder.CreateIndex(
                name: "IX_ForgivenessBatchLoans_UpdatedByUserId",
                table: "ForgivenessBatchLoans",
                column: "UpdatedByUserId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ForgivenessBatchLoans");

            migrationBuilder.DropTable(
                name: "ForgivenessBatches");
        }
    }
}
