using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sls.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AchReturns : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "AchReturnCode",
                table: "Payments",
                type: "char(3)",
                unicode: false,
                fixedLength: true,
                maxLength: 3,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "AchReturnCode",
                table: "GroupPayments",
                type: "char(3)",
                unicode: false,
                fixedLength: true,
                maxLength: 3,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "AchNotifications",
                columns: table => new
                {
                    AchNotificationId = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    AchFileId = table.Column<int>(type: "int", nullable: false),
                    AchEntryId = table.Column<int>(type: "int", nullable: true),
                    OriginalTraceNumber = table.Column<string>(type: "char(15)", unicode: false, fixedLength: true, maxLength: 15, nullable: false),
                    NoticeTraceNumber = table.Column<string>(type: "char(15)", unicode: false, fixedLength: true, maxLength: 15, nullable: false),
                    ChangeCode = table.Column<string>(type: "char(3)", unicode: false, fixedLength: true, maxLength: 3, nullable: false),
                    CorrectedData = table.Column<byte[]>(type: "varbinary(max)", nullable: false),
                    RawRecords = table.Column<byte[]>(type: "varbinary(max)", nullable: false),
                    DuplicateKey = table.Column<string>(type: "char(64)", unicode: false, fixedLength: true, maxLength: 64, nullable: false),
                    Status = table.Column<string>(type: "varchar(10)", unicode: false, maxLength: 10, nullable: false),
                    ReviewedByUserId = table.Column<int>(type: "int", nullable: true),
                    ReviewedDate = table.Column<DateOnly>(type: "date", nullable: true),
                    ReviewNote = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedByUserId = table.Column<int>(type: "int", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedByUserId = table.Column<int>(type: "int", nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AchNotifications", x => x.AchNotificationId);
                    table.CheckConstraint("CK_AchNotificationOfChange_Status", "[Status] IN ('PENDING', 'APPLIED', 'REJECTED')");
                    table.ForeignKey(
                        name: "FK_AchNotifications_AchEntries_AchEntryId",
                        column: x => x.AchEntryId,
                        principalTable: "AchEntries",
                        principalColumn: "AchEntryId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_AchNotifications_AchFiles_AchFileId",
                        column: x => x.AchFileId,
                        principalTable: "AchFiles",
                        principalColumn: "AchFileId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_AchNotifications_AppUsers_CreatedByUserId",
                        column: x => x.CreatedByUserId,
                        principalTable: "AppUsers",
                        principalColumn: "UserId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_AchNotifications_AppUsers_UpdatedByUserId",
                        column: x => x.UpdatedByUserId,
                        principalTable: "AppUsers",
                        principalColumn: "UserId",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "AchReturnRules",
                columns: table => new
                {
                    ReasonCode = table.Column<string>(type: "char(3)", unicode: false, fixedLength: true, maxLength: 3, nullable: false),
                    Description = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    Action = table.Column<string>(type: "varchar(8)", unicode: false, maxLength: 8, nullable: false),
                    MaxRetries = table.Column<byte>(type: "tinyint", nullable: true),
                    ChargeReturnedFee = table.Column<bool>(type: "bit", nullable: false),
                    IsActive = table.Column<bool>(type: "bit", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedByUserId = table.Column<int>(type: "int", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedByUserId = table.Column<int>(type: "int", nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AchReturnRules", x => x.ReasonCode);
                    table.CheckConstraint("CK_AchReturnRule_Action", "[Action] IN ('RETRY', 'STOPACH', 'REVIEW', 'NONE')");
                    table.ForeignKey(
                        name: "FK_AchReturnRules_AppUsers_CreatedByUserId",
                        column: x => x.CreatedByUserId,
                        principalTable: "AppUsers",
                        principalColumn: "UserId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_AchReturnRules_AppUsers_UpdatedByUserId",
                        column: x => x.UpdatedByUserId,
                        principalTable: "AppUsers",
                        principalColumn: "UserId",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "AchReturns",
                columns: table => new
                {
                    AchReturnId = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    AchFileId = table.Column<int>(type: "int", nullable: false),
                    AchEntryId = table.Column<int>(type: "int", nullable: true),
                    OriginalTraceNumber = table.Column<string>(type: "char(15)", unicode: false, fixedLength: true, maxLength: 15, nullable: false),
                    ReturnTraceNumber = table.Column<string>(type: "char(15)", unicode: false, fixedLength: true, maxLength: 15, nullable: false),
                    ReasonCode = table.Column<string>(type: "char(3)", unicode: false, fixedLength: true, maxLength: 3, nullable: false),
                    Amount = table.Column<decimal>(type: "decimal(19,2)", precision: 19, scale: 2, nullable: false),
                    AddendaInformation = table.Column<string>(type: "nvarchar(44)", maxLength: 44, nullable: true),
                    DateOfDeath = table.Column<DateOnly>(type: "date", nullable: true),
                    RawRecords = table.Column<byte[]>(type: "varbinary(max)", nullable: false),
                    DuplicateKey = table.Column<string>(type: "char(64)", unicode: false, fixedLength: true, maxLength: 64, nullable: false),
                    Disposition = table.Column<string>(type: "varchar(10)", unicode: false, maxLength: 10, nullable: false),
                    ReturnRuleAction = table.Column<string>(type: "varchar(8)", unicode: false, maxLength: 8, nullable: true),
                    Problem = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: true),
                    ProcessedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedByUserId = table.Column<int>(type: "int", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedByUserId = table.Column<int>(type: "int", nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AchReturns", x => x.AchReturnId);
                    table.CheckConstraint("CK_AchReturn_Disposition", "[Disposition] IN ('REVERSED', 'NOTED', 'UNMATCHED', 'REVIEW', 'DUPLICATE')");
                    table.ForeignKey(
                        name: "FK_AchReturns_AchEntries_AchEntryId",
                        column: x => x.AchEntryId,
                        principalTable: "AchEntries",
                        principalColumn: "AchEntryId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_AchReturns_AchFiles_AchFileId",
                        column: x => x.AchFileId,
                        principalTable: "AchFiles",
                        principalColumn: "AchFileId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_AchReturns_AppUsers_CreatedByUserId",
                        column: x => x.CreatedByUserId,
                        principalTable: "AppUsers",
                        principalColumn: "UserId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_AchReturns_AppUsers_UpdatedByUserId",
                        column: x => x.UpdatedByUserId,
                        principalTable: "AppUsers",
                        principalColumn: "UserId",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_AchNotifications_AchEntryId",
                table: "AchNotifications",
                column: "AchEntryId");

            migrationBuilder.CreateIndex(
                name: "IX_AchNotifications_AchFileId",
                table: "AchNotifications",
                column: "AchFileId");

            migrationBuilder.CreateIndex(
                name: "IX_AchNotifications_CreatedByUserId",
                table: "AchNotifications",
                column: "CreatedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_AchNotifications_DuplicateKey",
                table: "AchNotifications",
                column: "DuplicateKey",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_AchNotifications_UpdatedByUserId",
                table: "AchNotifications",
                column: "UpdatedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_AchReturnRules_CreatedByUserId",
                table: "AchReturnRules",
                column: "CreatedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_AchReturnRules_UpdatedByUserId",
                table: "AchReturnRules",
                column: "UpdatedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_AchReturns_AchEntryId",
                table: "AchReturns",
                column: "AchEntryId");

            migrationBuilder.CreateIndex(
                name: "IX_AchReturns_AchFileId",
                table: "AchReturns",
                column: "AchFileId");

            migrationBuilder.CreateIndex(
                name: "IX_AchReturns_CreatedByUserId",
                table: "AchReturns",
                column: "CreatedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_AchReturns_DuplicateKey",
                table: "AchReturns",
                column: "DuplicateKey",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_AchReturns_OriginalTraceNumber",
                table: "AchReturns",
                column: "OriginalTraceNumber");

            migrationBuilder.CreateIndex(
                name: "IX_AchReturns_UpdatedByUserId",
                table: "AchReturns",
                column: "UpdatedByUserId");

            // The starting return rules, from the ACH file layouts reference (docs/02-data-model.md, "AchReturnRule"). Staff confirm and change them (Q-163);
            // a code that is not in the table is treated as REVIEW.
            migrationBuilder.Sql(@"
                INSERT INTO [AchReturnRules] ([ReasonCode], [Description], [Action], [MaxRetries], [ChargeReturnedFee], [IsActive], [CreatedAtUtc], [CreatedByUserId], [UpdatedAtUtc], [UpdatedByUserId])
                VALUES
                ('R01', N'Insufficient funds', 'RETRY', 1, 1, 1, SYSUTCDATETIME(), 1, SYSUTCDATETIME(), 1),
                ('R02', N'Account closed', 'STOPACH', NULL, 0, 1, SYSUTCDATETIME(), 1, SYSUTCDATETIME(), 1),
                ('R03', N'No account or unable to locate account', 'STOPACH', NULL, 0, 1, SYSUTCDATETIME(), 1, SYSUTCDATETIME(), 1),
                ('R04', N'Invalid account number structure', 'STOPACH', NULL, 0, 1, SYSUTCDATETIME(), 1, SYSUTCDATETIME(), 1),
                ('R07', N'Authorization revoked by customer', 'REVIEW', NULL, 0, 1, SYSUTCDATETIME(), 1, SYSUTCDATETIME(), 1),
                ('R08', N'Payment stopped', 'REVIEW', NULL, 0, 1, SYSUTCDATETIME(), 1, SYSUTCDATETIME(), 1),
                ('R09', N'Uncollected funds', 'RETRY', 1, 1, 1, SYSUTCDATETIME(), 1, SYSUTCDATETIME(), 1),
                ('R10', N'Customer advises not authorized', 'REVIEW', NULL, 0, 1, SYSUTCDATETIME(), 1, SYSUTCDATETIME(), 1),
                ('R11', N'Entry not in accordance with the terms of the authorization', 'REVIEW', NULL, 0, 1, SYSUTCDATETIME(), 1, SYSUTCDATETIME(), 1),
                ('R16', N'Account frozen', 'REVIEW', NULL, 0, 1, SYSUTCDATETIME(), 1, SYSUTCDATETIME(), 1),
                ('R20', N'Non-transaction account', 'STOPACH', NULL, 0, 1, SYSUTCDATETIME(), 1, SYSUTCDATETIME(), 1),
                ('R29', N'Corporate customer advises not authorized', 'REVIEW', NULL, 0, 1, SYSUTCDATETIME(), 1, SYSUTCDATETIME(), 1),
                ('R51', N'Item related to an RCK entry (unusual for PPD and WEB loan debits)', 'REVIEW', NULL, 0, 1, SYSUTCDATETIME(), 1, SYSUTCDATETIME(), 1)");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "AchNotifications");

            migrationBuilder.DropTable(
                name: "AchReturnRules");

            migrationBuilder.DropTable(
                name: "AchReturns");

            migrationBuilder.DropColumn(
                name: "AchReturnCode",
                table: "Payments");

            migrationBuilder.DropColumn(
                name: "AchReturnCode",
                table: "GroupPayments");
        }
    }
}
