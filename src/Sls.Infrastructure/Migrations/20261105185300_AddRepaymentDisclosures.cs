using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sls.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddRepaymentDisclosures : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "DisclosureNotices",
                table: "LoanPrograms",
                type: "nvarchar(2000)",
                maxLength: 2000,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "DisclosureRepaymentTerms",
                table: "LoanPrograms",
                type: "nvarchar(1000)",
                maxLength: 1000,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "DisclosureTemplateCode",
                table: "Lenders",
                type: "varchar(20)",
                unicode: false,
                maxLength: 20,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "RepaymentDisclosures",
                columns: table => new
                {
                    RepaymentDisclosureId = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    PersonId = table.Column<int>(type: "int", nullable: false),
                    LenderId = table.Column<int>(type: "int", nullable: false),
                    BillingGroupId = table.Column<int>(type: "int", nullable: true),
                    Reason = table.Column<string>(type: "varchar(10)", unicode: false, maxLength: 10, nullable: false),
                    RequestedLoanId = table.Column<int>(type: "int", nullable: true),
                    Status = table.Column<string>(type: "varchar(10)", unicode: false, maxLength: 10, nullable: false),
                    HeldReason = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    DisclosureDate = table.Column<DateOnly>(type: "date", nullable: true),
                    PersonAddressId = table.Column<int>(type: "int", nullable: true),
                    TemplateCode = table.Column<string>(type: "varchar(20)", unicode: false, maxLength: 20, nullable: true),
                    TemplateVersion = table.Column<int>(type: "int", nullable: true),
                    AmountPaidToBorrower = table.Column<decimal>(type: "decimal(19,2)", precision: 19, scale: 2, nullable: true),
                    InitialFinanceCharges = table.Column<decimal>(type: "decimal(19,2)", precision: 19, scale: 2, nullable: true),
                    AmountFinanced = table.Column<decimal>(type: "decimal(19,2)", precision: 19, scale: 2, nullable: true),
                    FinanceCharge = table.Column<decimal>(type: "decimal(19,2)", precision: 19, scale: 2, nullable: true),
                    TotalOfPayments = table.Column<decimal>(type: "decimal(19,2)", precision: 19, scale: 2, nullable: true),
                    AnnualPercentageRate = table.Column<decimal>(type: "decimal(9,6)", precision: 9, scale: 6, nullable: true),
                    NumberOfPayments = table.Column<int>(type: "int", nullable: true),
                    FirstPaymentDate = table.Column<DateOnly>(type: "date", nullable: true),
                    FinalPaymentDate = table.Column<DateOnly>(type: "date", nullable: true),
                    PdfContent = table.Column<byte[]>(type: "varbinary(max)", nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedByUserId = table.Column<int>(type: "int", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedByUserId = table.Column<int>(type: "int", nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RepaymentDisclosures", x => x.RepaymentDisclosureId);
                    table.CheckConstraint("CK_RepaymentDisclosure_Made", "[Status] = 'REQUESTED' OR ([DisclosureDate] IS NOT NULL AND [PdfContent] IS NOT NULL)");
                    table.CheckConstraint("CK_RepaymentDisclosure_Reason", "[Reason] IN ('NEW', 'TERMS', 'REQUEST')");
                    table.CheckConstraint("CK_RepaymentDisclosure_Requested", "[Reason] <> 'REQUEST' OR [RequestedLoanId] IS NOT NULL");
                    table.CheckConstraint("CK_RepaymentDisclosure_Status", "[Status] IN ('REQUESTED', 'READY', 'PRINTED', 'MAILED', 'HELD')");
                    table.ForeignKey(
                        name: "FK_RepaymentDisclosures_AppUsers_CreatedByUserId",
                        column: x => x.CreatedByUserId,
                        principalTable: "AppUsers",
                        principalColumn: "UserId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_RepaymentDisclosures_AppUsers_UpdatedByUserId",
                        column: x => x.UpdatedByUserId,
                        principalTable: "AppUsers",
                        principalColumn: "UserId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_RepaymentDisclosures_BillingGroups_BillingGroupId",
                        column: x => x.BillingGroupId,
                        principalTable: "BillingGroups",
                        principalColumn: "BillingGroupId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_RepaymentDisclosures_CorrespondenceTemplates_TemplateCode",
                        column: x => x.TemplateCode,
                        principalTable: "CorrespondenceTemplates",
                        principalColumn: "TemplateCode",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_RepaymentDisclosures_Lenders_LenderId",
                        column: x => x.LenderId,
                        principalTable: "Lenders",
                        principalColumn: "LenderId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_RepaymentDisclosures_Loans_RequestedLoanId",
                        column: x => x.RequestedLoanId,
                        principalTable: "Loans",
                        principalColumn: "LoanId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_RepaymentDisclosures_People_PersonId",
                        column: x => x.PersonId,
                        principalTable: "People",
                        principalColumn: "PersonId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_RepaymentDisclosures_PersonAddresses_PersonAddressId",
                        column: x => x.PersonAddressId,
                        principalTable: "PersonAddresses",
                        principalColumn: "PersonAddressId",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "RepaymentDisclosureLoans",
                columns: table => new
                {
                    RepaymentDisclosureLoanId = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    RepaymentDisclosureId = table.Column<int>(type: "int", nullable: false),
                    LoanId = table.Column<int>(type: "int", nullable: false),
                    Sequence = table.Column<byte>(type: "tinyint", nullable: false),
                    InterestRate = table.Column<decimal>(type: "decimal(9,6)", precision: 9, scale: 6, nullable: false),
                    PrincipalBalance = table.Column<decimal>(type: "decimal(19,2)", precision: 19, scale: 2, nullable: false),
                    InterestAndFees = table.Column<decimal>(type: "decimal(19,2)", precision: 19, scale: 2, nullable: false),
                    AmountPastDue = table.Column<decimal>(type: "decimal(19,2)", precision: 19, scale: 2, nullable: false),
                    TotalDue = table.Column<decimal>(type: "decimal(19,2)", precision: 19, scale: 2, nullable: false),
                    PaymentDueDate = table.Column<DateOnly>(type: "date", nullable: false),
                    AmountFinanced = table.Column<decimal>(type: "decimal(19,2)", precision: 19, scale: 2, nullable: false),
                    FinanceCharge = table.Column<decimal>(type: "decimal(19,2)", precision: 19, scale: 2, nullable: false),
                    TotalOfPayments = table.Column<decimal>(type: "decimal(19,2)", precision: 19, scale: 2, nullable: false),
                    AnnualPercentageRate = table.Column<decimal>(type: "decimal(9,6)", precision: 9, scale: 6, nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedByUserId = table.Column<int>(type: "int", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedByUserId = table.Column<int>(type: "int", nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RepaymentDisclosureLoans", x => x.RepaymentDisclosureLoanId);
                    table.CheckConstraint("CK_RepaymentDisclosureLoan_Sequence", "[Sequence] BETWEEN 1 AND 16");
                    table.ForeignKey(
                        name: "FK_RepaymentDisclosureLoans_AppUsers_CreatedByUserId",
                        column: x => x.CreatedByUserId,
                        principalTable: "AppUsers",
                        principalColumn: "UserId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_RepaymentDisclosureLoans_AppUsers_UpdatedByUserId",
                        column: x => x.UpdatedByUserId,
                        principalTable: "AppUsers",
                        principalColumn: "UserId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_RepaymentDisclosureLoans_Loans_LoanId",
                        column: x => x.LoanId,
                        principalTable: "Loans",
                        principalColumn: "LoanId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_RepaymentDisclosureLoans_RepaymentDisclosures_RepaymentDisclosureId",
                        column: x => x.RepaymentDisclosureId,
                        principalTable: "RepaymentDisclosures",
                        principalColumn: "RepaymentDisclosureId",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Lenders_DisclosureTemplateCode",
                table: "Lenders",
                column: "DisclosureTemplateCode");

            migrationBuilder.CreateIndex(
                name: "IX_RepaymentDisclosureLoans_CreatedByUserId",
                table: "RepaymentDisclosureLoans",
                column: "CreatedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_RepaymentDisclosureLoans_LoanId",
                table: "RepaymentDisclosureLoans",
                column: "LoanId");

            migrationBuilder.CreateIndex(
                name: "IX_RepaymentDisclosureLoans_RepaymentDisclosureId_LoanId",
                table: "RepaymentDisclosureLoans",
                columns: new[] { "RepaymentDisclosureId", "LoanId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_RepaymentDisclosureLoans_UpdatedByUserId",
                table: "RepaymentDisclosureLoans",
                column: "UpdatedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_RepaymentDisclosures_BillingGroupId",
                table: "RepaymentDisclosures",
                column: "BillingGroupId");

            migrationBuilder.CreateIndex(
                name: "IX_RepaymentDisclosures_CreatedByUserId",
                table: "RepaymentDisclosures",
                column: "CreatedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_RepaymentDisclosures_LenderId",
                table: "RepaymentDisclosures",
                column: "LenderId");

            migrationBuilder.CreateIndex(
                name: "IX_RepaymentDisclosures_PersonAddressId",
                table: "RepaymentDisclosures",
                column: "PersonAddressId");

            migrationBuilder.CreateIndex(
                name: "IX_RepaymentDisclosures_PersonId",
                table: "RepaymentDisclosures",
                column: "PersonId");

            migrationBuilder.CreateIndex(
                name: "IX_RepaymentDisclosures_RequestedLoanId",
                table: "RepaymentDisclosures",
                column: "RequestedLoanId");

            migrationBuilder.CreateIndex(
                name: "IX_RepaymentDisclosures_Status_DisclosureDate",
                table: "RepaymentDisclosures",
                columns: new[] { "Status", "DisclosureDate" });

            migrationBuilder.CreateIndex(
                name: "IX_RepaymentDisclosures_TemplateCode",
                table: "RepaymentDisclosures",
                column: "TemplateCode");

            migrationBuilder.CreateIndex(
                name: "IX_RepaymentDisclosures_UpdatedByUserId",
                table: "RepaymentDisclosures",
                column: "UpdatedByUserId");

            migrationBuilder.AddForeignKey(
                name: "FK_Lenders_CorrespondenceTemplates_DisclosureTemplateCode",
                table: "Lenders",
                column: "DisclosureTemplateCode",
                principalTable: "CorrespondenceTemplates",
                principalColumn: "TemplateCode",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Lenders_CorrespondenceTemplates_DisclosureTemplateCode",
                table: "Lenders");

            migrationBuilder.DropTable(
                name: "RepaymentDisclosureLoans");

            migrationBuilder.DropTable(
                name: "RepaymentDisclosures");

            migrationBuilder.DropIndex(
                name: "IX_Lenders_DisclosureTemplateCode",
                table: "Lenders");

            migrationBuilder.DropColumn(
                name: "DisclosureNotices",
                table: "LoanPrograms");

            migrationBuilder.DropColumn(
                name: "DisclosureRepaymentTerms",
                table: "LoanPrograms");

            migrationBuilder.DropColumn(
                name: "DisclosureTemplateCode",
                table: "Lenders");
        }
    }
}
