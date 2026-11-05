using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sls.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddMonthlyBills : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_CorrespondenceTemplate_Channel",
                table: "CorrespondenceTemplates");

            migrationBuilder.AddColumn<byte>(
                name: "BillDaysBeforeDue",
                table: "LoanPrograms",
                type: "tinyint",
                nullable: false,
                defaultValue: (byte)21);

            migrationBuilder.AddColumn<string>(
                name: "BillReferenceCode",
                table: "Lenders",
                type: "nvarchar(30)",
                maxLength: 30,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "BillTemplateCode",
                table: "Lenders",
                type: "varchar(20)",
                unicode: false,
                maxLength: 20,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "PaymentAddressLine1",
                table: "Lenders",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "PaymentAddressLine2",
                table: "Lenders",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "PaymentAddressLine3",
                table: "Lenders",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "PaymentCity",
                table: "Lenders",
                type: "nvarchar(60)",
                maxLength: 60,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "PaymentCountryCode",
                table: "Lenders",
                type: "char(2)",
                unicode: false,
                fixedLength: true,
                maxLength: 2,
                nullable: false,
                defaultValue: "US");

            migrationBuilder.AddColumn<string>(
                name: "PaymentPostalCode",
                table: "Lenders",
                type: "nvarchar(20)",
                maxLength: 20,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "PaymentStateProvince",
                table: "Lenders",
                type: "nvarchar(60)",
                maxLength: 60,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Website",
                table: "Lenders",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "BillMessages",
                columns: table => new
                {
                    BillMessageId = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    LenderId = table.Column<int>(type: "int", nullable: false),
                    LoanTypeCode = table.Column<string>(type: "varchar(10)", unicode: false, maxLength: 10, nullable: true),
                    Title = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    Body = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: false),
                    StartDate = table.Column<DateOnly>(type: "date", nullable: false),
                    EndDate = table.Column<DateOnly>(type: "date", nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedByUserId = table.Column<int>(type: "int", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedByUserId = table.Column<int>(type: "int", nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_BillMessages", x => x.BillMessageId);
                    table.CheckConstraint("CK_BillMessage_Dates", "[EndDate] IS NULL OR [EndDate] >= [StartDate]");
                    table.ForeignKey(
                        name: "FK_BillMessages_AppUsers_CreatedByUserId",
                        column: x => x.CreatedByUserId,
                        principalTable: "AppUsers",
                        principalColumn: "UserId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_BillMessages_AppUsers_UpdatedByUserId",
                        column: x => x.UpdatedByUserId,
                        principalTable: "AppUsers",
                        principalColumn: "UserId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_BillMessages_Lenders_LenderId",
                        column: x => x.LenderId,
                        principalTable: "Lenders",
                        principalColumn: "LenderId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_BillMessages_LoanPrograms_LoanTypeCode",
                        column: x => x.LoanTypeCode,
                        principalTable: "LoanPrograms",
                        principalColumn: "LoanTypeCode",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "BillingStatements",
                columns: table => new
                {
                    BillingStatementId = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    PersonId = table.Column<int>(type: "int", nullable: false),
                    LenderId = table.Column<int>(type: "int", nullable: false),
                    BillingGroupId = table.Column<int>(type: "int", nullable: true),
                    DueDate = table.Column<DateOnly>(type: "date", nullable: false),
                    BilledDate = table.Column<DateOnly>(type: "date", nullable: false),
                    PeriodStartDate = table.Column<DateOnly>(type: "date", nullable: false),
                    BillType = table.Column<string>(type: "char(1)", unicode: false, fixedLength: true, maxLength: 1, nullable: false),
                    AmountPastDue = table.Column<decimal>(type: "decimal(19,2)", precision: 19, scale: 2, nullable: false),
                    CurrentDue = table.Column<decimal>(type: "decimal(19,2)", precision: 19, scale: 2, nullable: false),
                    LateFeesDue = table.Column<decimal>(type: "decimal(19,2)", precision: 19, scale: 2, nullable: false),
                    TotalDue = table.Column<decimal>(type: "decimal(19,2)", precision: 19, scale: 2, nullable: false),
                    PaymentsReceived = table.Column<decimal>(type: "decimal(19,2)", precision: 19, scale: 2, nullable: false),
                    PrincipalPaid = table.Column<decimal>(type: "decimal(19,2)", precision: 19, scale: 2, nullable: false),
                    InterestPaid = table.Column<decimal>(type: "decimal(19,2)", precision: 19, scale: 2, nullable: false),
                    FeesPaid = table.Column<decimal>(type: "decimal(19,2)", precision: 19, scale: 2, nullable: false),
                    LastPaymentDate = table.Column<DateOnly>(type: "date", nullable: true),
                    AchDebitDate = table.Column<DateOnly>(type: "date", nullable: true),
                    PersonAddressId = table.Column<int>(type: "int", nullable: true),
                    BillMessageId = table.Column<int>(type: "int", nullable: true),
                    TemplateCode = table.Column<string>(type: "varchar(20)", unicode: false, maxLength: 20, nullable: false),
                    TemplateVersion = table.Column<int>(type: "int", nullable: false),
                    PdfContent = table.Column<byte[]>(type: "varbinary(max)", nullable: false),
                    PrintStatus = table.Column<string>(type: "varchar(10)", unicode: false, maxLength: 10, nullable: false),
                    HeldReason = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    ReplacesBillingStatementId = table.Column<int>(type: "int", nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedByUserId = table.Column<int>(type: "int", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedByUserId = table.Column<int>(type: "int", nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_BillingStatements", x => x.BillingStatementId);
                    table.CheckConstraint("CK_BillingStatement_BillType", "[BillType] IN ('A', 'P')");
                    table.CheckConstraint("CK_BillingStatement_PrintStatus", "[PrintStatus] IN ('READY', 'PRINTED', 'MAILED', 'HELD', 'REPLACED')");
                    table.CheckConstraint("CK_BillingStatement_TotalDue", "[TotalDue] = [AmountPastDue] + [CurrentDue] + [LateFeesDue]");
                    table.ForeignKey(
                        name: "FK_BillingStatements_AppUsers_CreatedByUserId",
                        column: x => x.CreatedByUserId,
                        principalTable: "AppUsers",
                        principalColumn: "UserId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_BillingStatements_AppUsers_UpdatedByUserId",
                        column: x => x.UpdatedByUserId,
                        principalTable: "AppUsers",
                        principalColumn: "UserId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_BillingStatements_BillMessages_BillMessageId",
                        column: x => x.BillMessageId,
                        principalTable: "BillMessages",
                        principalColumn: "BillMessageId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_BillingStatements_BillingGroups_BillingGroupId",
                        column: x => x.BillingGroupId,
                        principalTable: "BillingGroups",
                        principalColumn: "BillingGroupId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_BillingStatements_BillingStatements_ReplacesBillingStatementId",
                        column: x => x.ReplacesBillingStatementId,
                        principalTable: "BillingStatements",
                        principalColumn: "BillingStatementId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_BillingStatements_CorrespondenceTemplates_TemplateCode",
                        column: x => x.TemplateCode,
                        principalTable: "CorrespondenceTemplates",
                        principalColumn: "TemplateCode",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_BillingStatements_Lenders_LenderId",
                        column: x => x.LenderId,
                        principalTable: "Lenders",
                        principalColumn: "LenderId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_BillingStatements_People_PersonId",
                        column: x => x.PersonId,
                        principalTable: "People",
                        principalColumn: "PersonId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_BillingStatements_PersonAddresses_PersonAddressId",
                        column: x => x.PersonAddressId,
                        principalTable: "PersonAddresses",
                        principalColumn: "PersonAddressId",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "BillingStatementLoans",
                columns: table => new
                {
                    BillingStatementLoanId = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    BillingStatementId = table.Column<int>(type: "int", nullable: false),
                    LoanId = table.Column<int>(type: "int", nullable: false),
                    DueDate = table.Column<DateOnly>(type: "date", nullable: true),
                    Sequence = table.Column<byte>(type: "tinyint", nullable: false),
                    Installment = table.Column<decimal>(type: "decimal(19,2)", precision: 19, scale: 2, nullable: false),
                    AmountPastDue = table.Column<decimal>(type: "decimal(19,2)", precision: 19, scale: 2, nullable: false),
                    CurrentDue = table.Column<decimal>(type: "decimal(19,2)", precision: 19, scale: 2, nullable: false),
                    LateFeesDue = table.Column<decimal>(type: "decimal(19,2)", precision: 19, scale: 2, nullable: false),
                    TotalDue = table.Column<decimal>(type: "decimal(19,2)", precision: 19, scale: 2, nullable: false),
                    InterestRate = table.Column<decimal>(type: "decimal(9,6)", precision: 9, scale: 6, nullable: false),
                    PrincipalBalance = table.Column<decimal>(type: "decimal(19,2)", precision: 19, scale: 2, nullable: false),
                    InterestAccrued = table.Column<decimal>(type: "decimal(19,2)", precision: 19, scale: 2, nullable: false),
                    PaymentsReceived = table.Column<decimal>(type: "decimal(19,2)", precision: 19, scale: 2, nullable: false),
                    PrincipalPaid = table.Column<decimal>(type: "decimal(19,2)", precision: 19, scale: 2, nullable: false),
                    InterestPaid = table.Column<decimal>(type: "decimal(19,2)", precision: 19, scale: 2, nullable: false),
                    FeesPaid = table.Column<decimal>(type: "decimal(19,2)", precision: 19, scale: 2, nullable: false),
                    NextPaymentDueDate = table.Column<DateOnly>(type: "date", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedByUserId = table.Column<int>(type: "int", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedByUserId = table.Column<int>(type: "int", nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_BillingStatementLoans", x => x.BillingStatementLoanId);
                    table.CheckConstraint("CK_BillingStatementLoan_Sequence", "[Sequence] BETWEEN 1 AND 16");
                    table.ForeignKey(
                        name: "FK_BillingStatementLoans_AppUsers_CreatedByUserId",
                        column: x => x.CreatedByUserId,
                        principalTable: "AppUsers",
                        principalColumn: "UserId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_BillingStatementLoans_AppUsers_UpdatedByUserId",
                        column: x => x.UpdatedByUserId,
                        principalTable: "AppUsers",
                        principalColumn: "UserId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_BillingStatementLoans_BillingStatements_BillingStatementId",
                        column: x => x.BillingStatementId,
                        principalTable: "BillingStatements",
                        principalColumn: "BillingStatementId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_BillingStatementLoans_Loans_LoanId",
                        column: x => x.LoanId,
                        principalTable: "Loans",
                        principalColumn: "LoanId",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.AddCheckConstraint(
                name: "CK_LoanProgram_BillDaysBeforeDue",
                table: "LoanPrograms",
                sql: "[BillDaysBeforeDue] BETWEEN 1 AND 25");

            migrationBuilder.CreateIndex(
                name: "IX_Lenders_BillTemplateCode",
                table: "Lenders",
                column: "BillTemplateCode");

            migrationBuilder.AddCheckConstraint(
                name: "CK_CorrespondenceTemplate_Channel",
                table: "CorrespondenceTemplates",
                sql: "[Channel] IN ('E', 'L', 'B')");

            migrationBuilder.CreateIndex(
                name: "IX_BillingStatementLoans_BillingStatementId",
                table: "BillingStatementLoans",
                column: "BillingStatementId");

            migrationBuilder.CreateIndex(
                name: "IX_BillingStatementLoans_CreatedByUserId",
                table: "BillingStatementLoans",
                column: "CreatedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_BillingStatementLoans_LoanId_DueDate",
                table: "BillingStatementLoans",
                columns: new[] { "LoanId", "DueDate" },
                unique: true,
                filter: "[DueDate] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_BillingStatementLoans_UpdatedByUserId",
                table: "BillingStatementLoans",
                column: "UpdatedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_BillingStatements_BillingGroupId",
                table: "BillingStatements",
                column: "BillingGroupId");

            migrationBuilder.CreateIndex(
                name: "IX_BillingStatements_BillMessageId",
                table: "BillingStatements",
                column: "BillMessageId");

            migrationBuilder.CreateIndex(
                name: "IX_BillingStatements_CreatedByUserId",
                table: "BillingStatements",
                column: "CreatedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_BillingStatements_LenderId",
                table: "BillingStatements",
                column: "LenderId");

            migrationBuilder.CreateIndex(
                name: "IX_BillingStatements_PersonAddressId",
                table: "BillingStatements",
                column: "PersonAddressId");

            migrationBuilder.CreateIndex(
                name: "IX_BillingStatements_PersonId_BilledDate",
                table: "BillingStatements",
                columns: new[] { "PersonId", "BilledDate" });

            migrationBuilder.CreateIndex(
                name: "IX_BillingStatements_PrintStatus_BilledDate",
                table: "BillingStatements",
                columns: new[] { "PrintStatus", "BilledDate" });

            migrationBuilder.CreateIndex(
                name: "IX_BillingStatements_ReplacesBillingStatementId",
                table: "BillingStatements",
                column: "ReplacesBillingStatementId");

            migrationBuilder.CreateIndex(
                name: "IX_BillingStatements_TemplateCode",
                table: "BillingStatements",
                column: "TemplateCode");

            migrationBuilder.CreateIndex(
                name: "IX_BillingStatements_UpdatedByUserId",
                table: "BillingStatements",
                column: "UpdatedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_BillMessages_CreatedByUserId",
                table: "BillMessages",
                column: "CreatedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_BillMessages_LenderId_StartDate",
                table: "BillMessages",
                columns: new[] { "LenderId", "StartDate" });

            migrationBuilder.CreateIndex(
                name: "IX_BillMessages_LoanTypeCode",
                table: "BillMessages",
                column: "LoanTypeCode");

            migrationBuilder.CreateIndex(
                name: "IX_BillMessages_UpdatedByUserId",
                table: "BillMessages",
                column: "UpdatedByUserId");

            migrationBuilder.AddForeignKey(
                name: "FK_Lenders_CorrespondenceTemplates_BillTemplateCode",
                table: "Lenders",
                column: "BillTemplateCode",
                principalTable: "CorrespondenceTemplates",
                principalColumn: "TemplateCode",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Lenders_CorrespondenceTemplates_BillTemplateCode",
                table: "Lenders");

            migrationBuilder.DropTable(
                name: "BillingStatementLoans");

            migrationBuilder.DropTable(
                name: "BillingStatements");

            migrationBuilder.DropTable(
                name: "BillMessages");

            migrationBuilder.DropCheckConstraint(
                name: "CK_LoanProgram_BillDaysBeforeDue",
                table: "LoanPrograms");

            migrationBuilder.DropIndex(
                name: "IX_Lenders_BillTemplateCode",
                table: "Lenders");

            migrationBuilder.DropCheckConstraint(
                name: "CK_CorrespondenceTemplate_Channel",
                table: "CorrespondenceTemplates");

            migrationBuilder.DropColumn(
                name: "BillDaysBeforeDue",
                table: "LoanPrograms");

            migrationBuilder.DropColumn(
                name: "BillReferenceCode",
                table: "Lenders");

            migrationBuilder.DropColumn(
                name: "BillTemplateCode",
                table: "Lenders");

            migrationBuilder.DropColumn(
                name: "PaymentAddressLine1",
                table: "Lenders");

            migrationBuilder.DropColumn(
                name: "PaymentAddressLine2",
                table: "Lenders");

            migrationBuilder.DropColumn(
                name: "PaymentAddressLine3",
                table: "Lenders");

            migrationBuilder.DropColumn(
                name: "PaymentCity",
                table: "Lenders");

            migrationBuilder.DropColumn(
                name: "PaymentCountryCode",
                table: "Lenders");

            migrationBuilder.DropColumn(
                name: "PaymentPostalCode",
                table: "Lenders");

            migrationBuilder.DropColumn(
                name: "PaymentStateProvince",
                table: "Lenders");

            migrationBuilder.DropColumn(
                name: "Website",
                table: "Lenders");

            migrationBuilder.AddCheckConstraint(
                name: "CK_CorrespondenceTemplate_Channel",
                table: "CorrespondenceTemplates",
                sql: "[Channel] IN ('E', 'L')");
        }
    }
}
