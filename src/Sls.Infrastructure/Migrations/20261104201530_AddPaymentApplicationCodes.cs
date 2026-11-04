using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sls.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddPaymentApplicationCodes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "AdvancesDueDate",
                table: "Payments",
                type: "bit",
                nullable: false,
                defaultValue: true);

            migrationBuilder.AddColumn<string>(
                name: "ApplicationCode",
                table: "Payments",
                type: "varchar(10)",
                unicode: false,
                maxLength: 10,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ApplicationMethod",
                table: "Payments",
                type: "varchar(10)",
                unicode: false,
                maxLength: 10,
                nullable: false,
                defaultValue: "STANDARD");

            migrationBuilder.CreateTable(
                name: "PaymentApplicationCodes",
                columns: table => new
                {
                    ApplicationCode = table.Column<string>(type: "varchar(10)", unicode: false, maxLength: 10, nullable: false),
                    Description = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    ApplicationMethod = table.Column<string>(type: "varchar(10)", unicode: false, maxLength: 10, nullable: false),
                    AdvancesDueDate = table.Column<bool>(type: "bit", nullable: false),
                    IsActive = table.Column<bool>(type: "bit", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedByUserId = table.Column<int>(type: "int", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedByUserId = table.Column<int>(type: "int", nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PaymentApplicationCodes", x => x.ApplicationCode);
                    table.CheckConstraint("CK_PaymentApplicationCode_ApplicationMethod", "[ApplicationMethod] IN ('STANDARD', 'PRINCIPAL', 'INTEREST', 'LATEFEE')");
                    table.ForeignKey(
                        name: "FK_PaymentApplicationCodes_AppUsers_CreatedByUserId",
                        column: x => x.CreatedByUserId,
                        principalTable: "AppUsers",
                        principalColumn: "UserId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_PaymentApplicationCodes_AppUsers_UpdatedByUserId",
                        column: x => x.UpdatedByUserId,
                        principalTable: "AppUsers",
                        principalColumn: "UserId",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Payments_ApplicationCode",
                table: "Payments",
                column: "ApplicationCode");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Payment_ApplicationMethod",
                table: "Payments",
                sql: "[ApplicationMethod] IN ('STANDARD', 'PRINCIPAL', 'INTEREST', 'LATEFEE')");

            migrationBuilder.CreateIndex(
                name: "IX_PaymentApplicationCodes_CreatedByUserId",
                table: "PaymentApplicationCodes",
                column: "CreatedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_PaymentApplicationCodes_UpdatedByUserId",
                table: "PaymentApplicationCodes",
                column: "UpdatedByUserId");

            migrationBuilder.AddForeignKey(
                name: "FK_Payments_PaymentApplicationCodes_ApplicationCode",
                table: "Payments",
                column: "ApplicationCode",
                principalTable: "PaymentApplicationCodes",
                principalColumn: "ApplicationCode",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Payments_PaymentApplicationCodes_ApplicationCode",
                table: "Payments");

            migrationBuilder.DropTable(
                name: "PaymentApplicationCodes");

            migrationBuilder.DropIndex(
                name: "IX_Payments_ApplicationCode",
                table: "Payments");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Payment_ApplicationMethod",
                table: "Payments");

            migrationBuilder.DropColumn(
                name: "AdvancesDueDate",
                table: "Payments");

            migrationBuilder.DropColumn(
                name: "ApplicationCode",
                table: "Payments");

            migrationBuilder.DropColumn(
                name: "ApplicationMethod",
                table: "Payments");
        }
    }
}
