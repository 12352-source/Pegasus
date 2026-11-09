using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sls.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class ScraChecks : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ScraChecks",
                columns: table => new
                {
                    ScraCheckId = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    StatusDate = table.Column<DateOnly>(type: "date", nullable: false),
                    PersonCount = table.Column<int>(type: "int", nullable: false),
                    FileCount = table.Column<int>(type: "int", nullable: false),
                    Status = table.Column<string>(type: "varchar(10)", unicode: false, maxLength: 10, nullable: false),
                    LastReturnLoadedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedByUserId = table.Column<int>(type: "int", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedByUserId = table.Column<int>(type: "int", nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ScraChecks", x => x.ScraCheckId);
                    table.CheckConstraint("CK_ScraCheck_Status", "[Status] IN ('MADE', 'RETURNED')");
                    table.ForeignKey(
                        name: "FK_ScraChecks_AppUsers_CreatedByUserId",
                        column: x => x.CreatedByUserId,
                        principalTable: "AppUsers",
                        principalColumn: "UserId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ScraChecks_AppUsers_UpdatedByUserId",
                        column: x => x.UpdatedByUserId,
                        principalTable: "AppUsers",
                        principalColumn: "UserId",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ScraCheckPeople",
                columns: table => new
                {
                    ScraCheckPersonId = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    ScraCheckId = table.Column<int>(type: "int", nullable: false),
                    PersonId = table.Column<int>(type: "int", nullable: false),
                    FileNumber = table.Column<short>(type: "smallint", nullable: false),
                    CustomerRecordId = table.Column<string>(type: "varchar(28)", unicode: false, maxLength: 28, nullable: false),
                    Outcome = table.Column<string>(type: "varchar(10)", unicode: false, maxLength: 10, nullable: true),
                    ReturnedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    ActiveDuty = table.Column<string>(type: "char(1)", unicode: false, nullable: true),
                    LeftActiveDuty = table.Column<string>(type: "char(1)", unicode: false, nullable: true),
                    FutureCallUp = table.Column<string>(type: "char(1)", unicode: false, nullable: true),
                    ActiveDutyStartDate = table.Column<DateOnly>(type: "date", nullable: true),
                    ActiveDutyEndDate = table.Column<DateOnly>(type: "date", nullable: true),
                    CallUpStartDate = table.Column<DateOnly>(type: "date", nullable: true),
                    CallUpEndDate = table.Column<DateOnly>(type: "date", nullable: true),
                    ServiceComponent = table.Column<string>(type: "varchar(2)", unicode: false, maxLength: 2, nullable: true),
                    CallUpServiceComponent = table.Column<string>(type: "varchar(2)", unicode: false, maxLength: 2, nullable: true),
                    MatchCode = table.Column<string>(type: "char(1)", unicode: false, nullable: true),
                    ErrorCode = table.Column<string>(type: "char(1)", unicode: false, nullable: true),
                    MatchedOn = table.Column<DateOnly>(type: "date", nullable: true),
                    CertificateId = table.Column<string>(type: "varchar(15)", unicode: false, maxLength: 15, nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedByUserId = table.Column<int>(type: "int", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedByUserId = table.Column<int>(type: "int", nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ScraCheckPeople", x => x.ScraCheckPersonId);
                    table.CheckConstraint("CK_ScraCheckPerson_Outcome", "[Outcome] IS NULL OR [Outcome] IN ('MILITARY', 'NONE', 'UNKNOWN', 'ERROR')");
                    table.CheckConstraint("CK_ScraCheckPerson_Returned", "[Outcome] IS NULL OR [ReturnedAtUtc] IS NOT NULL");
                    table.ForeignKey(
                        name: "FK_ScraCheckPeople_AppUsers_CreatedByUserId",
                        column: x => x.CreatedByUserId,
                        principalTable: "AppUsers",
                        principalColumn: "UserId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ScraCheckPeople_AppUsers_UpdatedByUserId",
                        column: x => x.UpdatedByUserId,
                        principalTable: "AppUsers",
                        principalColumn: "UserId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ScraCheckPeople_People_PersonId",
                        column: x => x.PersonId,
                        principalTable: "People",
                        principalColumn: "PersonId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ScraCheckPeople_ScraChecks_ScraCheckId",
                        column: x => x.ScraCheckId,
                        principalTable: "ScraChecks",
                        principalColumn: "ScraCheckId",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ScraCheckPeople_CreatedByUserId",
                table: "ScraCheckPeople",
                column: "CreatedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_ScraCheckPeople_CustomerRecordId",
                table: "ScraCheckPeople",
                column: "CustomerRecordId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ScraCheckPeople_PersonId",
                table: "ScraCheckPeople",
                column: "PersonId");

            migrationBuilder.CreateIndex(
                name: "IX_ScraCheckPeople_ScraCheckId_PersonId",
                table: "ScraCheckPeople",
                columns: new[] { "ScraCheckId", "PersonId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ScraCheckPeople_UpdatedByUserId",
                table: "ScraCheckPeople",
                column: "UpdatedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_ScraChecks_CreatedByUserId",
                table: "ScraChecks",
                column: "CreatedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_ScraChecks_UpdatedByUserId",
                table: "ScraChecks",
                column: "UpdatedByUserId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ScraCheckPeople");

            migrationBuilder.DropTable(
                name: "ScraChecks");
        }
    }
}
