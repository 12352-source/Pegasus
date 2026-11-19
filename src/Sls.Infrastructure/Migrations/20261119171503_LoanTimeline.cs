using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sls.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class LoanTimeline : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "LoanEvents",
                columns: table => new
                {
                    LoanEventId = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    LoanId = table.Column<int>(type: "int", nullable: false),
                    EventDate = table.Column<DateOnly>(type: "date", nullable: false),
                    EventType = table.Column<string>(type: "varchar(20)", unicode: false, maxLength: 20, nullable: false),
                    Summary = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    Details = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true),
                    PaymentTermId = table.Column<int>(type: "int", nullable: true),
                    LoanDefermentId = table.Column<int>(type: "int", nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedByUserId = table.Column<int>(type: "int", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedByUserId = table.Column<int>(type: "int", nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LoanEvents", x => x.LoanEventId);
                    table.CheckConstraint("CK_LoanEvent_EventType", "[EventType] IN ('LOADED', 'TERMS_GENERATED', 'TERMS_CHANGED', 'DEFERMENT_BEGAN', 'DEFERMENT_ENDED', 'DEFERMENT_MOVED', 'ACH_BEGAN', 'ACH_ENDED', 'RATE_CHANGED', 'STATUS_CHANGED', 'FORGIVEN', 'FEE_CHARGED', 'FEE_WAIVED', 'DISCLOSURE_SENT', 'FIRST_DELINQUENT', 'CAUGHT_UP')");
                    table.ForeignKey(
                        name: "FK_LoanEvents_AppUsers_CreatedByUserId",
                        column: x => x.CreatedByUserId,
                        principalTable: "AppUsers",
                        principalColumn: "UserId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_LoanEvents_AppUsers_UpdatedByUserId",
                        column: x => x.UpdatedByUserId,
                        principalTable: "AppUsers",
                        principalColumn: "UserId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_LoanEvents_LoanDeferments_LoanDefermentId",
                        column: x => x.LoanDefermentId,
                        principalTable: "LoanDeferments",
                        principalColumn: "LoanDefermentId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_LoanEvents_Loans_LoanId",
                        column: x => x.LoanId,
                        principalTable: "Loans",
                        principalColumn: "LoanId",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_LoanEvents_CreatedByUserId",
                table: "LoanEvents",
                column: "CreatedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_LoanEvents_LoanDefermentId",
                table: "LoanEvents",
                column: "LoanDefermentId");

            migrationBuilder.CreateIndex(
                name: "IX_LoanEvents_LoanId_EventDate_LoanEventId",
                table: "LoanEvents",
                columns: new[] { "LoanId", "EventDate", "LoanEventId" });

            migrationBuilder.CreateIndex(
                name: "IX_LoanEvents_UpdatedByUserId",
                table: "LoanEvents",
                column: "UpdatedByUserId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "LoanEvents");
        }
    }
}
