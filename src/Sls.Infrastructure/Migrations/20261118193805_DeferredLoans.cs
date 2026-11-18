using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sls.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class DeferredLoans : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_Loan_LoanStatus",
                table: "Loans");

            migrationBuilder.AlterColumn<DateOnly>(
                name: "DueDateBefore",
                table: "Payments",
                type: "date",
                nullable: true,
                oldClrType: typeof(DateOnly),
                oldType: "date");

            migrationBuilder.AlterColumn<DateOnly>(
                name: "DueDateAfter",
                table: "Payments",
                type: "date",
                nullable: true,
                oldClrType: typeof(DateOnly),
                oldType: "date");

            migrationBuilder.AlterColumn<byte>(
                name: "PaymentDueDay",
                table: "Loans",
                type: "tinyint",
                nullable: true,
                oldClrType: typeof(byte),
                oldType: "tinyint");

            migrationBuilder.AlterColumn<DateOnly>(
                name: "NextPaymentDueDate",
                table: "Loans",
                type: "date",
                nullable: true,
                oldClrType: typeof(DateOnly),
                oldType: "date");

            migrationBuilder.AddColumn<DateOnly>(
                name: "RepaymentTriggerDate",
                table: "Loans",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "DefaultDefermentMonths",
                table: "LoanPrograms",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "LoadsIntoDefermentTypeCode",
                table: "LoanPrograms",
                type: "varchar(10)",
                unicode: false,
                maxLength: 10,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "DefermentTypes",
                columns: table => new
                {
                    DefermentTypeCode = table.Column<string>(type: "varchar(10)", unicode: false, maxLength: 10, nullable: false),
                    Description = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    IsActive = table.Column<bool>(type: "bit", nullable: false),
                    RequiresSpecialPermission = table.Column<bool>(type: "bit", nullable: false),
                    PendingTermsDaysBefore = table.Column<int>(type: "int", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedByUserId = table.Column<int>(type: "int", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedByUserId = table.Column<int>(type: "int", nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DefermentTypes", x => x.DefermentTypeCode);
                    table.CheckConstraint("CK_DefermentType_PendingTermsDaysBefore", "[PendingTermsDaysBefore] BETWEEN 0 AND 365");
                    table.ForeignKey(
                        name: "FK_DefermentTypes_AppUsers_CreatedByUserId",
                        column: x => x.CreatedByUserId,
                        principalTable: "AppUsers",
                        principalColumn: "UserId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_DefermentTypes_AppUsers_UpdatedByUserId",
                        column: x => x.UpdatedByUserId,
                        principalTable: "AppUsers",
                        principalColumn: "UserId",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "LoanDeferments",
                columns: table => new
                {
                    LoanDefermentId = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    LoanId = table.Column<int>(type: "int", nullable: false),
                    DefermentTypeCode = table.Column<string>(type: "varchar(10)", unicode: false, maxLength: 10, nullable: false),
                    StartDate = table.Column<DateOnly>(type: "date", nullable: false),
                    ExpectedEndDate = table.Column<DateOnly>(type: "date", nullable: false),
                    EndDate = table.Column<DateOnly>(type: "date", nullable: true),
                    Status = table.Column<string>(type: "varchar(10)", unicode: false, maxLength: 10, nullable: false),
                    IsRestrictedType = table.Column<bool>(type: "bit", nullable: false),
                    Note = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedByUserId = table.Column<int>(type: "int", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedByUserId = table.Column<int>(type: "int", nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LoanDeferments", x => x.LoanDefermentId);
                    table.CheckConstraint("CK_LoanDeferment_DefermentDates", "[ExpectedEndDate] >= [StartDate] AND ([EndDate] IS NULL OR [EndDate] >= [StartDate])");
                    table.CheckConstraint("CK_LoanDeferment_Status", "[Status] IN ('OPEN', 'ENDED', 'CANCELLED')");
                    table.ForeignKey(
                        name: "FK_LoanDeferments_AppUsers_CreatedByUserId",
                        column: x => x.CreatedByUserId,
                        principalTable: "AppUsers",
                        principalColumn: "UserId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_LoanDeferments_AppUsers_UpdatedByUserId",
                        column: x => x.UpdatedByUserId,
                        principalTable: "AppUsers",
                        principalColumn: "UserId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_LoanDeferments_DefermentTypes_DefermentTypeCode",
                        column: x => x.DefermentTypeCode,
                        principalTable: "DefermentTypes",
                        principalColumn: "DefermentTypeCode",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_LoanDeferments_Loans_LoanId",
                        column: x => x.LoanId,
                        principalTable: "Loans",
                        principalColumn: "LoanId",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "LoanProgramDefermentTypes",
                columns: table => new
                {
                    LoanTypeCode = table.Column<string>(type: "varchar(10)", unicode: false, maxLength: 10, nullable: false),
                    DefermentTypeCode = table.Column<string>(type: "varchar(10)", unicode: false, maxLength: 10, nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedByUserId = table.Column<int>(type: "int", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedByUserId = table.Column<int>(type: "int", nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LoanProgramDefermentTypes", x => new { x.LoanTypeCode, x.DefermentTypeCode });
                    table.ForeignKey(
                        name: "FK_LoanProgramDefermentTypes_AppUsers_CreatedByUserId",
                        column: x => x.CreatedByUserId,
                        principalTable: "AppUsers",
                        principalColumn: "UserId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_LoanProgramDefermentTypes_AppUsers_UpdatedByUserId",
                        column: x => x.UpdatedByUserId,
                        principalTable: "AppUsers",
                        principalColumn: "UserId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_LoanProgramDefermentTypes_DefermentTypes_DefermentTypeCode",
                        column: x => x.DefermentTypeCode,
                        principalTable: "DefermentTypes",
                        principalColumn: "DefermentTypeCode",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_LoanProgramDefermentTypes_LoanPrograms_LoanTypeCode",
                        column: x => x.LoanTypeCode,
                        principalTable: "LoanPrograms",
                        principalColumn: "LoanTypeCode",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.AddCheckConstraint(
                name: "CK_Loan_LoanStatus",
                table: "Loans",
                sql: "[LoanStatus] IN ('ACTIVE', 'PAIDOFF', 'CLOSED', 'DEFERRED')");

            migrationBuilder.CreateIndex(
                name: "IX_LoanPrograms_LoadsIntoDefermentTypeCode",
                table: "LoanPrograms",
                column: "LoadsIntoDefermentTypeCode");

            migrationBuilder.AddCheckConstraint(
                name: "CK_LoanProgram_DefaultDefermentMonths",
                table: "LoanPrograms",
                sql: "[DefaultDefermentMonths] IS NULL OR [DefaultDefermentMonths] BETWEEN 0 AND 240");

            migrationBuilder.CreateIndex(
                name: "IX_DefermentTypes_CreatedByUserId",
                table: "DefermentTypes",
                column: "CreatedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_DefermentTypes_UpdatedByUserId",
                table: "DefermentTypes",
                column: "UpdatedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_LoanDeferments_CreatedByUserId",
                table: "LoanDeferments",
                column: "CreatedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_LoanDeferments_DefermentTypeCode",
                table: "LoanDeferments",
                column: "DefermentTypeCode");

            migrationBuilder.CreateIndex(
                name: "IX_LoanDeferments_UpdatedByUserId",
                table: "LoanDeferments",
                column: "UpdatedByUserId");

            migrationBuilder.CreateIndex(
                name: "UX_LoanDeferment_OneOpen",
                table: "LoanDeferments",
                column: "LoanId",
                unique: true,
                filter: "[Status] = 'OPEN'");

            migrationBuilder.CreateIndex(
                name: "IX_LoanProgramDefermentTypes_CreatedByUserId",
                table: "LoanProgramDefermentTypes",
                column: "CreatedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_LoanProgramDefermentTypes_DefermentTypeCode",
                table: "LoanProgramDefermentTypes",
                column: "DefermentTypeCode");

            migrationBuilder.CreateIndex(
                name: "IX_LoanProgramDefermentTypes_UpdatedByUserId",
                table: "LoanProgramDefermentTypes",
                column: "UpdatedByUserId");

            migrationBuilder.AddForeignKey(
                name: "FK_LoanPrograms_DefermentTypes_LoadsIntoDefermentTypeCode",
                table: "LoanPrograms",
                column: "LoadsIntoDefermentTypeCode",
                principalTable: "DefermentTypes",
                principalColumn: "DefermentTypeCode",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_LoanPrograms_DefermentTypes_LoadsIntoDefermentTypeCode",
                table: "LoanPrograms");

            migrationBuilder.DropTable(
                name: "LoanDeferments");

            migrationBuilder.DropTable(
                name: "LoanProgramDefermentTypes");

            migrationBuilder.DropTable(
                name: "DefermentTypes");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Loan_LoanStatus",
                table: "Loans");

            migrationBuilder.DropIndex(
                name: "IX_LoanPrograms_LoadsIntoDefermentTypeCode",
                table: "LoanPrograms");

            migrationBuilder.DropCheckConstraint(
                name: "CK_LoanProgram_DefaultDefermentMonths",
                table: "LoanPrograms");

            migrationBuilder.DropColumn(
                name: "RepaymentTriggerDate",
                table: "Loans");

            migrationBuilder.DropColumn(
                name: "DefaultDefermentMonths",
                table: "LoanPrograms");

            migrationBuilder.DropColumn(
                name: "LoadsIntoDefermentTypeCode",
                table: "LoanPrograms");

            migrationBuilder.AlterColumn<DateOnly>(
                name: "DueDateBefore",
                table: "Payments",
                type: "date",
                nullable: false,
                defaultValue: new DateOnly(1, 1, 1),
                oldClrType: typeof(DateOnly),
                oldType: "date",
                oldNullable: true);

            migrationBuilder.AlterColumn<DateOnly>(
                name: "DueDateAfter",
                table: "Payments",
                type: "date",
                nullable: false,
                defaultValue: new DateOnly(1, 1, 1),
                oldClrType: typeof(DateOnly),
                oldType: "date",
                oldNullable: true);

            migrationBuilder.AlterColumn<byte>(
                name: "PaymentDueDay",
                table: "Loans",
                type: "tinyint",
                nullable: false,
                defaultValue: (byte)0,
                oldClrType: typeof(byte),
                oldType: "tinyint",
                oldNullable: true);

            migrationBuilder.AlterColumn<DateOnly>(
                name: "NextPaymentDueDate",
                table: "Loans",
                type: "date",
                nullable: false,
                defaultValue: new DateOnly(1, 1, 1),
                oldClrType: typeof(DateOnly),
                oldType: "date",
                oldNullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "CK_Loan_LoanStatus",
                table: "Loans",
                sql: "[LoanStatus] IN ('ACTIVE', 'PAIDOFF', 'CLOSED')");
        }
    }
}
