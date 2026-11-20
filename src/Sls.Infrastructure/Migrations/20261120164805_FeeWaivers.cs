using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sls.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class FeeWaivers : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "LoanFeeWaivers",
                columns: table => new
                {
                    LoanFeeWaiverId = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    LoanFeeId = table.Column<int>(type: "int", nullable: false),
                    Amount = table.Column<decimal>(type: "decimal(19,2)", precision: 19, scale: 2, nullable: false),
                    Reason = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: false),
                    WaivedDate = table.Column<DateOnly>(type: "date", nullable: false),
                    IsReversed = table.Column<bool>(type: "bit", nullable: false),
                    ReversedDate = table.Column<DateOnly>(type: "date", nullable: true),
                    ReversalReason = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedByUserId = table.Column<int>(type: "int", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedByUserId = table.Column<int>(type: "int", nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LoanFeeWaivers", x => x.LoanFeeWaiverId);
                    table.CheckConstraint("CK_LoanFeeWaiver_Amount", "[Amount] > 0");
                    table.ForeignKey(
                        name: "FK_LoanFeeWaivers_AppUsers_CreatedByUserId",
                        column: x => x.CreatedByUserId,
                        principalTable: "AppUsers",
                        principalColumn: "UserId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_LoanFeeWaivers_AppUsers_UpdatedByUserId",
                        column: x => x.UpdatedByUserId,
                        principalTable: "AppUsers",
                        principalColumn: "UserId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_LoanFeeWaivers_LoanFees_LoanFeeId",
                        column: x => x.LoanFeeId,
                        principalTable: "LoanFees",
                        principalColumn: "LoanFeeId",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_LoanFeeWaivers_CreatedByUserId",
                table: "LoanFeeWaivers",
                column: "CreatedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_LoanFeeWaivers_LoanFeeId",
                table: "LoanFeeWaivers",
                column: "LoanFeeId");

            migrationBuilder.CreateIndex(
                name: "IX_LoanFeeWaivers_UpdatedByUserId",
                table: "LoanFeeWaivers",
                column: "UpdatedByUserId");

            // A waiver made before waivers were listed one by one becomes one row for its whole waived amount (docs/02-data-model.md, "LoanFee").
            migrationBuilder.Sql(@"
                INSERT INTO [LoanFeeWaivers] ([LoanFeeId], [Amount], [Reason], [WaivedDate], [IsReversed], [CreatedAtUtc], [CreatedByUserId], [UpdatedAtUtc], [UpdatedByUserId])
                SELECT [LoanFeeId], [WaivedAmount], N'Waived before waivers were listed one by one', [EffectiveDate], 0, SYSUTCDATETIME(), 1, SYSUTCDATETIME(), 1
                FROM [LoanFees] WHERE [WaivedAmount] > 0");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "LoanFeeWaivers");
        }
    }
}
