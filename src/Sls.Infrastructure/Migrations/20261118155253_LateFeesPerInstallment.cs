using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sls.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class LateFeesPerInstallment : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "LoanLateFeeId",
                table: "LoanTransactions",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "LateFeeLifetimeMaximum",
                table: "LoanPrograms",
                type: "decimal(19,2)",
                precision: 19,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "MinimumPastDueAmount",
                table: "LoanPrograms",
                type: "decimal(19,2)",
                precision: 19,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.CreateTable(
                name: "LoanLateFees",
                columns: table => new
                {
                    LoanLateFeeId = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    LoanId = table.Column<int>(type: "int", nullable: false),
                    InstallmentDueDate = table.Column<DateOnly>(type: "date", nullable: false),
                    DelinquencyStepId = table.Column<int>(type: "int", nullable: false),
                    DaysLateWhenAssessed = table.Column<int>(type: "int", nullable: false),
                    ScheduledPayment = table.Column<decimal>(type: "decimal(19,2)", precision: 19, scale: 2, nullable: false),
                    PartialDeducted = table.Column<decimal>(type: "decimal(19,2)", precision: 19, scale: 2, nullable: false),
                    BaseAmount = table.Column<decimal>(type: "decimal(19,2)", precision: 19, scale: 2, nullable: false),
                    FeeBeforeLimits = table.Column<decimal>(type: "decimal(19,2)", precision: 19, scale: 2, nullable: false),
                    FeeAmount = table.Column<decimal>(type: "decimal(19,2)", precision: 19, scale: 2, nullable: false),
                    AssessedDate = table.Column<DateOnly>(type: "date", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedByUserId = table.Column<int>(type: "int", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedByUserId = table.Column<int>(type: "int", nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LoanLateFees", x => x.LoanLateFeeId);
                    table.ForeignKey(
                        name: "FK_LoanLateFees_AppUsers_CreatedByUserId",
                        column: x => x.CreatedByUserId,
                        principalTable: "AppUsers",
                        principalColumn: "UserId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_LoanLateFees_AppUsers_UpdatedByUserId",
                        column: x => x.UpdatedByUserId,
                        principalTable: "AppUsers",
                        principalColumn: "UserId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_LoanLateFees_LoanProgramDelinquencySteps_DelinquencyStepId",
                        column: x => x.DelinquencyStepId,
                        principalTable: "LoanProgramDelinquencySteps",
                        principalColumn: "DelinquencyStepId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_LoanLateFees_Loans_LoanId",
                        column: x => x.LoanId,
                        principalTable: "Loans",
                        principalColumn: "LoanId",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_LoanTransactions_LoanLateFeeId",
                table: "LoanTransactions",
                column: "LoanLateFeeId");

            migrationBuilder.AddCheckConstraint(
                name: "CK_LoanProgram_LateFeeLifetimeRange",
                table: "LoanPrograms",
                sql: "[LateFeeLifetimeMaximum] IS NULL OR [LateFeeMaximum] IS NULL OR [LateFeeLifetimeMaximum] >= [LateFeeMaximum]");

            migrationBuilder.AddCheckConstraint(
                name: "CK_LoanProgram_MinimumPastDueAmount",
                table: "LoanPrograms",
                sql: "[MinimumPastDueAmount] >= 0");

            migrationBuilder.CreateIndex(
                name: "IX_LoanLateFees_CreatedByUserId",
                table: "LoanLateFees",
                column: "CreatedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_LoanLateFees_DelinquencyStepId",
                table: "LoanLateFees",
                column: "DelinquencyStepId");

            migrationBuilder.CreateIndex(
                name: "IX_LoanLateFees_LoanId_InstallmentDueDate",
                table: "LoanLateFees",
                columns: new[] { "LoanId", "InstallmentDueDate" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_LoanLateFees_UpdatedByUserId",
                table: "LoanLateFees",
                column: "UpdatedByUserId");

            migrationBuilder.AddForeignKey(
                name: "FK_LoanTransactions_LoanLateFees_LoanLateFeeId",
                table: "LoanTransactions",
                column: "LoanLateFeeId",
                principalTable: "LoanLateFees",
                principalColumn: "LoanLateFeeId",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_LoanTransactions_LoanLateFees_LoanLateFeeId",
                table: "LoanTransactions");

            migrationBuilder.DropTable(
                name: "LoanLateFees");

            migrationBuilder.DropIndex(
                name: "IX_LoanTransactions_LoanLateFeeId",
                table: "LoanTransactions");

            migrationBuilder.DropCheckConstraint(
                name: "CK_LoanProgram_LateFeeLifetimeRange",
                table: "LoanPrograms");

            migrationBuilder.DropCheckConstraint(
                name: "CK_LoanProgram_MinimumPastDueAmount",
                table: "LoanPrograms");

            migrationBuilder.DropColumn(
                name: "LoanLateFeeId",
                table: "LoanTransactions");

            migrationBuilder.DropColumn(
                name: "LateFeeLifetimeMaximum",
                table: "LoanPrograms");

            migrationBuilder.DropColumn(
                name: "MinimumPastDueAmount",
                table: "LoanPrograms");
        }
    }
}
