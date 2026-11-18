using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sls.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class LateScheduleDeliveries : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_LoanDelinquencyActions_LoanId_DelinquencyStepId_DelinquencyDueDate",
                table: "LoanDelinquencyActions");

            migrationBuilder.DropCheckConstraint(
                name: "CK_CorrespondenceTemplate_Channel",
                table: "CorrespondenceTemplates");

            migrationBuilder.AddColumn<byte>(
                name: "AttemptCount",
                table: "LoanDelinquencyActions",
                type: "tinyint",
                nullable: false,
                defaultValue: (byte)0);

            migrationBuilder.AddColumn<bool>(
                name: "CountsAsFired",
                table: "LoanDelinquencyActions",
                type: "bit",
                nullable: false,
                defaultValue: true);

            migrationBuilder.CreateTable(
                name: "LoanDelinquencyDeliveries",
                columns: table => new
                {
                    LoanDelinquencyDeliveryId = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    LoanDelinquencyActionId = table.Column<int>(type: "int", nullable: false),
                    PersonId = table.Column<int>(type: "int", nullable: false),
                    RoleCode = table.Column<string>(type: "char(1)", unicode: false, fixedLength: true, maxLength: 1, nullable: false),
                    Channel = table.Column<string>(type: "char(1)", unicode: false, fixedLength: true, maxLength: 1, nullable: false),
                    Status = table.Column<string>(type: "varchar(10)", unicode: false, maxLength: 10, nullable: false),
                    Detail = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: true),
                    GeneratedLetterId = table.Column<int>(type: "int", nullable: true),
                    AttemptedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedByUserId = table.Column<int>(type: "int", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedByUserId = table.Column<int>(type: "int", nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LoanDelinquencyDeliveries", x => x.LoanDelinquencyDeliveryId);
                    table.CheckConstraint("CK_LoanDelinquencyDelivery_Channel", "[Channel] IN ('E', 'N')");
                    table.CheckConstraint("CK_LoanDelinquencyDelivery_RoleCode", "[RoleCode] IN ('B', 'C')");
                    table.CheckConstraint("CK_LoanDelinquencyDelivery_Status", "[Status] IN ('SENT', 'FAILED', 'SKIPPED')");
                    table.ForeignKey(
                        name: "FK_LoanDelinquencyDeliveries_AppUsers_CreatedByUserId",
                        column: x => x.CreatedByUserId,
                        principalTable: "AppUsers",
                        principalColumn: "UserId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_LoanDelinquencyDeliveries_AppUsers_UpdatedByUserId",
                        column: x => x.UpdatedByUserId,
                        principalTable: "AppUsers",
                        principalColumn: "UserId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_LoanDelinquencyDeliveries_GeneratedLetters_GeneratedLetterId",
                        column: x => x.GeneratedLetterId,
                        principalTable: "GeneratedLetters",
                        principalColumn: "GeneratedLetterId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_LoanDelinquencyDeliveries_LoanDelinquencyActions_LoanDelinquencyActionId",
                        column: x => x.LoanDelinquencyActionId,
                        principalTable: "LoanDelinquencyActions",
                        principalColumn: "LoanDelinquencyActionId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_LoanDelinquencyDeliveries_People_PersonId",
                        column: x => x.PersonId,
                        principalTable: "People",
                        principalColumn: "PersonId",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_LoanDelinquencyActions_LoanId_DelinquencyStepId",
                table: "LoanDelinquencyActions",
                columns: new[] { "LoanId", "DelinquencyStepId" },
                unique: true,
                filter: "[CountsAsFired] = 1");

            migrationBuilder.AddCheckConstraint(
                name: "CK_CorrespondenceTemplate_Channel",
                table: "CorrespondenceTemplates",
                sql: "[Channel] IN ('E', 'L', 'B', 'N')");

            migrationBuilder.CreateIndex(
                name: "IX_LoanDelinquencyDeliveries_CreatedByUserId",
                table: "LoanDelinquencyDeliveries",
                column: "CreatedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_LoanDelinquencyDeliveries_GeneratedLetterId",
                table: "LoanDelinquencyDeliveries",
                column: "GeneratedLetterId");

            migrationBuilder.CreateIndex(
                name: "IX_LoanDelinquencyDeliveries_LoanDelinquencyActionId_PersonId_Channel",
                table: "LoanDelinquencyDeliveries",
                columns: new[] { "LoanDelinquencyActionId", "PersonId", "Channel" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_LoanDelinquencyDeliveries_PersonId",
                table: "LoanDelinquencyDeliveries",
                column: "PersonId");

            migrationBuilder.CreateIndex(
                name: "IX_LoanDelinquencyDeliveries_UpdatedByUserId",
                table: "LoanDelinquencyDeliveries",
                column: "UpdatedByUserId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "LoanDelinquencyDeliveries");

            migrationBuilder.DropIndex(
                name: "IX_LoanDelinquencyActions_LoanId_DelinquencyStepId",
                table: "LoanDelinquencyActions");

            migrationBuilder.DropCheckConstraint(
                name: "CK_CorrespondenceTemplate_Channel",
                table: "CorrespondenceTemplates");

            migrationBuilder.DropColumn(
                name: "AttemptCount",
                table: "LoanDelinquencyActions");

            migrationBuilder.DropColumn(
                name: "CountsAsFired",
                table: "LoanDelinquencyActions");

            migrationBuilder.CreateIndex(
                name: "IX_LoanDelinquencyActions_LoanId_DelinquencyStepId_DelinquencyDueDate",
                table: "LoanDelinquencyActions",
                columns: new[] { "LoanId", "DelinquencyStepId", "DelinquencyDueDate" },
                unique: true);

            migrationBuilder.AddCheckConstraint(
                name: "CK_CorrespondenceTemplate_Channel",
                table: "CorrespondenceTemplates",
                sql: "[Channel] IN ('E', 'L', 'B')");
        }
    }
}
