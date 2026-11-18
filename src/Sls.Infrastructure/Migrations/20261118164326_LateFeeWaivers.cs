using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sls.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class LateFeeWaivers : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<decimal>(
                name: "LateFeeWaived",
                table: "Loans",
                type: "decimal(19,2)",
                precision: 19,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "WaivedAmount",
                table: "LoanLateFees",
                type: "decimal(19,2)",
                precision: 19,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.CreateTable(
                name: "LoanLateFeeWaivers",
                columns: table => new
                {
                    LoanLateFeeWaiverId = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    LoanLateFeeId = table.Column<int>(type: "int", nullable: false),
                    Amount = table.Column<decimal>(type: "decimal(19,2)", precision: 19, scale: 2, nullable: false),
                    Reason = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    WaivedDate = table.Column<DateOnly>(type: "date", nullable: false),
                    IsReversed = table.Column<bool>(type: "bit", nullable: false),
                    ReversedDate = table.Column<DateOnly>(type: "date", nullable: true),
                    ReversalReason = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedByUserId = table.Column<int>(type: "int", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedByUserId = table.Column<int>(type: "int", nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LoanLateFeeWaivers", x => x.LoanLateFeeWaiverId);
                    table.CheckConstraint("CK_LoanLateFeeWaiver_Amount", "[Amount] > 0");
                    table.ForeignKey(
                        name: "FK_LoanLateFeeWaivers_AppUsers_CreatedByUserId",
                        column: x => x.CreatedByUserId,
                        principalTable: "AppUsers",
                        principalColumn: "UserId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_LoanLateFeeWaivers_AppUsers_UpdatedByUserId",
                        column: x => x.UpdatedByUserId,
                        principalTable: "AppUsers",
                        principalColumn: "UserId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_LoanLateFeeWaivers_LoanLateFees_LoanLateFeeId",
                        column: x => x.LoanLateFeeId,
                        principalTable: "LoanLateFees",
                        principalColumn: "LoanLateFeeId",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.AddCheckConstraint(
                name: "CK_LoanLateFee_WaivedAmount",
                table: "LoanLateFees",
                sql: "[WaivedAmount] >= 0 AND [WaivedAmount] <= [FeeAmount]");

            migrationBuilder.CreateIndex(
                name: "IX_LoanLateFeeWaivers_CreatedByUserId",
                table: "LoanLateFeeWaivers",
                column: "CreatedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_LoanLateFeeWaivers_LoanLateFeeId",
                table: "LoanLateFeeWaivers",
                column: "LoanLateFeeId");

            migrationBuilder.CreateIndex(
                name: "IX_LoanLateFeeWaivers_UpdatedByUserId",
                table: "LoanLateFeeWaivers",
                column: "UpdatedByUserId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "LoanLateFeeWaivers");

            migrationBuilder.DropCheckConstraint(
                name: "CK_LoanLateFee_WaivedAmount",
                table: "LoanLateFees");

            migrationBuilder.DropColumn(
                name: "LateFeeWaived",
                table: "Loans");

            migrationBuilder.DropColumn(
                name: "WaivedAmount",
                table: "LoanLateFees");
        }
    }
}
