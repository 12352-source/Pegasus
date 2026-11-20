using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sls.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AchOrigination : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "AchAccountType",
                table: "Loans",
                type: "char(1)",
                unicode: false,
                fixedLength: true,
                maxLength: 1,
                nullable: false,
                defaultValue: "C");

            migrationBuilder.AddColumn<string>(
                name: "AchAccountType",
                table: "BillingGroups",
                type: "char(1)",
                unicode: false,
                fixedLength: true,
                maxLength: 1,
                nullable: false,
                defaultValue: "C");

            migrationBuilder.CreateTable(
                name: "AchFiles",
                columns: table => new
                {
                    AchFileId = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    LenderId = table.Column<int>(type: "int", nullable: false),
                    Direction = table.Column<string>(type: "char(1)", unicode: false, fixedLength: true, maxLength: 1, nullable: false),
                    FileName = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    FileIdModifier = table.Column<string>(type: "char(1)", unicode: false, fixedLength: true, maxLength: 1, nullable: true),
                    EffectiveEntryDate = table.Column<DateOnly>(type: "date", nullable: true),
                    EntryCount = table.Column<int>(type: "int", nullable: false),
                    TotalDebit = table.Column<decimal>(type: "decimal(19,2)", precision: 19, scale: 2, nullable: false),
                    ContentHash = table.Column<string>(type: "char(64)", unicode: false, fixedLength: true, maxLength: 64, nullable: false),
                    Content = table.Column<byte[]>(type: "varbinary(max)", nullable: false),
                    Status = table.Column<string>(type: "varchar(12)", unicode: false, maxLength: 12, nullable: false),
                    Problem = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedByUserId = table.Column<int>(type: "int", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedByUserId = table.Column<int>(type: "int", nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AchFiles", x => x.AchFileId);
                    table.CheckConstraint("CK_AchFile_Direction", "[Direction] IN ('O', 'R')");
                    table.CheckConstraint("CK_AchFile_Status", "[Status] IN ('BUILT', 'DOWNLOADED', 'LOADED', 'REJECTED')");
                    table.ForeignKey(
                        name: "FK_AchFiles_AppUsers_CreatedByUserId",
                        column: x => x.CreatedByUserId,
                        principalTable: "AppUsers",
                        principalColumn: "UserId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_AchFiles_AppUsers_UpdatedByUserId",
                        column: x => x.UpdatedByUserId,
                        principalTable: "AppUsers",
                        principalColumn: "UserId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_AchFiles_Lenders_LenderId",
                        column: x => x.LenderId,
                        principalTable: "Lenders",
                        principalColumn: "LenderId",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "AchEntries",
                columns: table => new
                {
                    AchEntryId = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    AchFileId = table.Column<int>(type: "int", nullable: false),
                    LoanId = table.Column<int>(type: "int", nullable: true),
                    BillingGroupId = table.Column<int>(type: "int", nullable: true),
                    BillingStatementId = table.Column<int>(type: "int", nullable: true),
                    TraceNumber = table.Column<string>(type: "char(15)", unicode: false, fixedLength: true, maxLength: 15, nullable: false),
                    EntryClass = table.Column<string>(type: "char(3)", unicode: false, fixedLength: true, maxLength: 3, nullable: false),
                    TransactionCode = table.Column<string>(type: "char(2)", unicode: false, fixedLength: true, maxLength: 2, nullable: false),
                    Amount = table.Column<decimal>(type: "decimal(19,2)", precision: 19, scale: 2, nullable: false),
                    IsPrenote = table.Column<bool>(type: "bit", nullable: false),
                    LoanAchAuthorizationId = table.Column<int>(type: "int", nullable: true),
                    PaymentId = table.Column<int>(type: "int", nullable: true),
                    GroupPaymentId = table.Column<int>(type: "int", nullable: true),
                    Status = table.Column<string>(type: "varchar(10)", unicode: false, maxLength: 10, nullable: false),
                    Problem = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedByUserId = table.Column<int>(type: "int", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedByUserId = table.Column<int>(type: "int", nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AchEntries", x => x.AchEntryId);
                    table.CheckConstraint("CK_AchEntry_AchEntryAmount", "[Amount] >= 0");
                    table.CheckConstraint("CK_AchEntry_AchEntryTarget", "[LoanId] IS NOT NULL OR [BillingGroupId] IS NOT NULL");
                    table.CheckConstraint("CK_AchEntry_EntryClass", "[EntryClass] IN ('PPD', 'WEB', 'TEL')");
                    table.CheckConstraint("CK_AchEntry_Status", "[Status] IN ('BUILT', 'POSTED', 'RETURNED', 'CHANGED', 'PROBLEM')");
                    table.ForeignKey(
                        name: "FK_AchEntries_AchFiles_AchFileId",
                        column: x => x.AchFileId,
                        principalTable: "AchFiles",
                        principalColumn: "AchFileId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_AchEntries_AppUsers_CreatedByUserId",
                        column: x => x.CreatedByUserId,
                        principalTable: "AppUsers",
                        principalColumn: "UserId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_AchEntries_AppUsers_UpdatedByUserId",
                        column: x => x.UpdatedByUserId,
                        principalTable: "AppUsers",
                        principalColumn: "UserId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_AchEntries_BillingGroups_BillingGroupId",
                        column: x => x.BillingGroupId,
                        principalTable: "BillingGroups",
                        principalColumn: "BillingGroupId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_AchEntries_BillingStatements_BillingStatementId",
                        column: x => x.BillingStatementId,
                        principalTable: "BillingStatements",
                        principalColumn: "BillingStatementId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_AchEntries_GroupPayments_GroupPaymentId",
                        column: x => x.GroupPaymentId,
                        principalTable: "GroupPayments",
                        principalColumn: "GroupPaymentId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_AchEntries_LoanAchAuthorizations_LoanAchAuthorizationId",
                        column: x => x.LoanAchAuthorizationId,
                        principalTable: "LoanAchAuthorizations",
                        principalColumn: "LoanAchAuthorizationId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_AchEntries_Loans_LoanId",
                        column: x => x.LoanId,
                        principalTable: "Loans",
                        principalColumn: "LoanId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_AchEntries_Payments_PaymentId",
                        column: x => x.PaymentId,
                        principalTable: "Payments",
                        principalColumn: "PaymentId",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.AddCheckConstraint(
                name: "CK_Loan_AchAccountType",
                table: "Loans",
                sql: "[AchAccountType] IN ('C', 'S')");

            migrationBuilder.AddCheckConstraint(
                name: "CK_BillingGroup_AchAccountType",
                table: "BillingGroups",
                sql: "[AchAccountType] IN ('C', 'S')");

            migrationBuilder.CreateIndex(
                name: "IX_AchEntries_AchFileId",
                table: "AchEntries",
                column: "AchFileId");

            migrationBuilder.CreateIndex(
                name: "IX_AchEntries_BillingGroupId",
                table: "AchEntries",
                column: "BillingGroupId");

            migrationBuilder.CreateIndex(
                name: "IX_AchEntries_BillingStatementId",
                table: "AchEntries",
                column: "BillingStatementId",
                unique: true,
                filter: "[BillingStatementId] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_AchEntries_CreatedByUserId",
                table: "AchEntries",
                column: "CreatedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_AchEntries_GroupPaymentId",
                table: "AchEntries",
                column: "GroupPaymentId");

            migrationBuilder.CreateIndex(
                name: "IX_AchEntries_LoanAchAuthorizationId",
                table: "AchEntries",
                column: "LoanAchAuthorizationId");

            migrationBuilder.CreateIndex(
                name: "IX_AchEntries_LoanId",
                table: "AchEntries",
                column: "LoanId");

            migrationBuilder.CreateIndex(
                name: "IX_AchEntries_PaymentId",
                table: "AchEntries",
                column: "PaymentId");

            migrationBuilder.CreateIndex(
                name: "IX_AchEntries_TraceNumber",
                table: "AchEntries",
                column: "TraceNumber",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_AchEntries_UpdatedByUserId",
                table: "AchEntries",
                column: "UpdatedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_AchFiles_CreatedByUserId",
                table: "AchFiles",
                column: "CreatedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_AchFiles_LenderId_Direction_ContentHash",
                table: "AchFiles",
                columns: new[] { "LenderId", "Direction", "ContentHash" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_AchFiles_LenderId_EffectiveEntryDate",
                table: "AchFiles",
                columns: new[] { "LenderId", "EffectiveEntryDate" });

            migrationBuilder.CreateIndex(
                name: "IX_AchFiles_UpdatedByUserId",
                table: "AchFiles",
                column: "UpdatedByUserId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "AchEntries");

            migrationBuilder.DropTable(
                name: "AchFiles");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Loan_AchAccountType",
                table: "Loans");

            migrationBuilder.DropCheckConstraint(
                name: "CK_BillingGroup_AchAccountType",
                table: "BillingGroups");

            migrationBuilder.DropColumn(
                name: "AchAccountType",
                table: "Loans");

            migrationBuilder.DropColumn(
                name: "AchAccountType",
                table: "BillingGroups");
        }
    }
}
