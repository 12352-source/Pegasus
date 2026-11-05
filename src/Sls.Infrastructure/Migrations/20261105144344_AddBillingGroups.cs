using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sls.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddBillingGroups : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "GroupPaymentId",
                table: "Payments",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "BillingGroupId",
                table: "Loans",
                type: "int",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "BillingGroups",
                columns: table => new
                {
                    BillingGroupId = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    PersonId = table.Column<int>(type: "int", nullable: false),
                    LenderId = table.Column<int>(type: "int", nullable: false),
                    PaymentDueDay = table.Column<byte>(type: "tinyint", nullable: false),
                    PaymentMethod = table.Column<string>(type: "char(1)", unicode: false, fixedLength: true, maxLength: 1, nullable: false),
                    AchRoutingNumber = table.Column<string>(type: "char(9)", unicode: false, fixedLength: true, maxLength: 9, nullable: true),
                    AchAccountNumber = table.Column<byte[]>(type: "varbinary(256)", maxLength: 256, nullable: true),
                    Description = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedByUserId = table.Column<int>(type: "int", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedByUserId = table.Column<int>(type: "int", nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_BillingGroups", x => x.BillingGroupId);
                    table.CheckConstraint("CK_BillingGroup_AchDetails", "[PaymentMethod] <> 'A' OR ([AchRoutingNumber] IS NOT NULL AND [AchAccountNumber] IS NOT NULL)");
                    table.CheckConstraint("CK_BillingGroup_PaymentDueDay", "[PaymentDueDay] BETWEEN 1 AND 28");
                    table.CheckConstraint("CK_BillingGroup_PaymentMethod", "[PaymentMethod] IN ('A', 'P')");
                    table.ForeignKey(
                        name: "FK_BillingGroups_AppUsers_CreatedByUserId",
                        column: x => x.CreatedByUserId,
                        principalTable: "AppUsers",
                        principalColumn: "UserId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_BillingGroups_AppUsers_UpdatedByUserId",
                        column: x => x.UpdatedByUserId,
                        principalTable: "AppUsers",
                        principalColumn: "UserId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_BillingGroups_Lenders_LenderId",
                        column: x => x.LenderId,
                        principalTable: "Lenders",
                        principalColumn: "LenderId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_BillingGroups_People_PersonId",
                        column: x => x.PersonId,
                        principalTable: "People",
                        principalColumn: "PersonId",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "GroupPayments",
                columns: table => new
                {
                    GroupPaymentId = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    BillingGroupId = table.Column<int>(type: "int", nullable: false),
                    TotalAmount = table.Column<decimal>(type: "decimal(19,2)", precision: 19, scale: 2, nullable: false),
                    EffectiveDate = table.Column<DateOnly>(type: "date", nullable: false),
                    ProcessedDate = table.Column<DateOnly>(type: "date", nullable: false),
                    PaymentSource = table.Column<string>(type: "char(1)", unicode: false, fixedLength: true, maxLength: 1, nullable: false),
                    ApplicationCode = table.Column<string>(type: "varchar(10)", unicode: false, maxLength: 10, nullable: true),
                    IsReversed = table.Column<bool>(type: "bit", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedByUserId = table.Column<int>(type: "int", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedByUserId = table.Column<int>(type: "int", nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_GroupPayments", x => x.GroupPaymentId);
                    table.CheckConstraint("CK_GroupPayment_PaymentSource", "[PaymentSource] IN ('A', 'C', 'O')");
                    table.CheckConstraint("CK_GroupPayment_TotalAmount", "[TotalAmount] > 0");
                    table.ForeignKey(
                        name: "FK_GroupPayments_AppUsers_CreatedByUserId",
                        column: x => x.CreatedByUserId,
                        principalTable: "AppUsers",
                        principalColumn: "UserId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_GroupPayments_AppUsers_UpdatedByUserId",
                        column: x => x.UpdatedByUserId,
                        principalTable: "AppUsers",
                        principalColumn: "UserId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_GroupPayments_BillingGroups_BillingGroupId",
                        column: x => x.BillingGroupId,
                        principalTable: "BillingGroups",
                        principalColumn: "BillingGroupId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_GroupPayments_PaymentApplicationCodes_ApplicationCode",
                        column: x => x.ApplicationCode,
                        principalTable: "PaymentApplicationCodes",
                        principalColumn: "ApplicationCode",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Payments_GroupPaymentId",
                table: "Payments",
                column: "GroupPaymentId");

            migrationBuilder.CreateIndex(
                name: "IX_Loans_BillingGroupId",
                table: "Loans",
                column: "BillingGroupId");

            migrationBuilder.CreateIndex(
                name: "IX_BillingGroups_CreatedByUserId",
                table: "BillingGroups",
                column: "CreatedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_BillingGroups_LenderId",
                table: "BillingGroups",
                column: "LenderId");

            migrationBuilder.CreateIndex(
                name: "IX_BillingGroups_PersonId",
                table: "BillingGroups",
                column: "PersonId");

            migrationBuilder.CreateIndex(
                name: "IX_BillingGroups_UpdatedByUserId",
                table: "BillingGroups",
                column: "UpdatedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_GroupPayments_ApplicationCode",
                table: "GroupPayments",
                column: "ApplicationCode");

            migrationBuilder.CreateIndex(
                name: "IX_GroupPayments_BillingGroupId_EffectiveDate",
                table: "GroupPayments",
                columns: new[] { "BillingGroupId", "EffectiveDate" });

            migrationBuilder.CreateIndex(
                name: "IX_GroupPayments_CreatedByUserId",
                table: "GroupPayments",
                column: "CreatedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_GroupPayments_UpdatedByUserId",
                table: "GroupPayments",
                column: "UpdatedByUserId");

            migrationBuilder.AddForeignKey(
                name: "FK_Loans_BillingGroups_BillingGroupId",
                table: "Loans",
                column: "BillingGroupId",
                principalTable: "BillingGroups",
                principalColumn: "BillingGroupId",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_Payments_GroupPayments_GroupPaymentId",
                table: "Payments",
                column: "GroupPaymentId",
                principalTable: "GroupPayments",
                principalColumn: "GroupPaymentId",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Loans_BillingGroups_BillingGroupId",
                table: "Loans");

            migrationBuilder.DropForeignKey(
                name: "FK_Payments_GroupPayments_GroupPaymentId",
                table: "Payments");

            migrationBuilder.DropTable(
                name: "GroupPayments");

            migrationBuilder.DropTable(
                name: "BillingGroups");

            migrationBuilder.DropIndex(
                name: "IX_Payments_GroupPaymentId",
                table: "Payments");

            migrationBuilder.DropIndex(
                name: "IX_Loans_BillingGroupId",
                table: "Loans");

            migrationBuilder.DropColumn(
                name: "GroupPaymentId",
                table: "Payments");

            migrationBuilder.DropColumn(
                name: "BillingGroupId",
                table: "Loans");
        }
    }
}
