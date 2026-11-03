using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sls.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddDailyInterest : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "AccrualRuns",
                columns: table => new
                {
                    AccrualRunId = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    AsOfDate = table.Column<DateOnly>(type: "date", nullable: false),
                    StartedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CompletedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    LoanCount = table.Column<int>(type: "int", nullable: false),
                    FailedCount = table.Column<int>(type: "int", nullable: false),
                    TotalInterest = table.Column<decimal>(type: "decimal(19,6)", precision: 19, scale: 6, nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedByUserId = table.Column<int>(type: "int", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedByUserId = table.Column<int>(type: "int", nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AccrualRuns", x => x.AccrualRunId);
                    table.ForeignKey(
                        name: "FK_AccrualRuns_AppUsers_CreatedByUserId",
                        column: x => x.CreatedByUserId,
                        principalTable: "AppUsers",
                        principalColumn: "UserId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_AccrualRuns_AppUsers_UpdatedByUserId",
                        column: x => x.UpdatedByUserId,
                        principalTable: "AppUsers",
                        principalColumn: "UserId",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "LoanDailyInterest",
                columns: table => new
                {
                    LoanDailyInterestId = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    LoanId = table.Column<int>(type: "int", nullable: false),
                    InterestDate = table.Column<DateOnly>(type: "date", nullable: false),
                    PrincipalBalance = table.Column<decimal>(type: "decimal(19,2)", precision: 19, scale: 2, nullable: false),
                    AnnualRate = table.Column<decimal>(type: "decimal(9,6)", precision: 9, scale: 6, nullable: false),
                    DaysInYear = table.Column<short>(type: "smallint", nullable: false),
                    InterestAmount = table.Column<decimal>(type: "decimal(19,6)", precision: 19, scale: 6, nullable: false),
                    AccrualRunId = table.Column<int>(type: "int", nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedByUserId = table.Column<int>(type: "int", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedByUserId = table.Column<int>(type: "int", nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LoanDailyInterest", x => x.LoanDailyInterestId);
                    table.CheckConstraint("CK_LoanDailyInterest_DaysInYear", "[DaysInYear] IN (365, 366)");
                    table.ForeignKey(
                        name: "FK_LoanDailyInterest_AccrualRuns_AccrualRunId",
                        column: x => x.AccrualRunId,
                        principalTable: "AccrualRuns",
                        principalColumn: "AccrualRunId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_LoanDailyInterest_AppUsers_CreatedByUserId",
                        column: x => x.CreatedByUserId,
                        principalTable: "AppUsers",
                        principalColumn: "UserId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_LoanDailyInterest_AppUsers_UpdatedByUserId",
                        column: x => x.UpdatedByUserId,
                        principalTable: "AppUsers",
                        principalColumn: "UserId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_LoanDailyInterest_Loans_LoanId",
                        column: x => x.LoanId,
                        principalTable: "Loans",
                        principalColumn: "LoanId",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_AccrualRuns_AsOfDate",
                table: "AccrualRuns",
                column: "AsOfDate");

            migrationBuilder.CreateIndex(
                name: "IX_AccrualRuns_CreatedByUserId",
                table: "AccrualRuns",
                column: "CreatedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_AccrualRuns_UpdatedByUserId",
                table: "AccrualRuns",
                column: "UpdatedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_LoanDailyInterest_AccrualRunId",
                table: "LoanDailyInterest",
                column: "AccrualRunId");

            migrationBuilder.CreateIndex(
                name: "IX_LoanDailyInterest_CreatedByUserId",
                table: "LoanDailyInterest",
                column: "CreatedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_LoanDailyInterest_LoanId_InterestDate",
                table: "LoanDailyInterest",
                columns: new[] { "LoanId", "InterestDate" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_LoanDailyInterest_UpdatedByUserId",
                table: "LoanDailyInterest",
                column: "UpdatedByUserId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "LoanDailyInterest");

            migrationBuilder.DropTable(
                name: "AccrualRuns");
        }
    }
}
