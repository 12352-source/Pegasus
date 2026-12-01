using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sls.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class JobRuns : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "JobRuns",
                columns: table => new
                {
                    JobRunId = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    JobName = table.Column<string>(type: "varchar(20)", unicode: false, maxLength: 20, nullable: false),
                    Target = table.Column<string>(type: "varchar(4)", unicode: false, maxLength: 4, nullable: false),
                    SiteId = table.Column<string>(type: "varchar(30)", unicode: false, maxLength: 30, nullable: true),
                    MachineName = table.Column<string>(type: "nvarchar(60)", maxLength: 60, nullable: false),
                    StartedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    EndedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    ExitCode = table.Column<int>(type: "int", nullable: false),
                    Severity = table.Column<string>(type: "varchar(7)", unicode: false, maxLength: 7, nullable: false),
                    IsQuiet = table.Column<bool>(type: "bit", nullable: false),
                    Summary = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: false),
                    Output = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    HookOutput = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    ReviewedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    ReviewedByUserId = table.Column<int>(type: "int", nullable: true),
                    ReviewNote = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedByUserId = table.Column<int>(type: "int", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedByUserId = table.Column<int>(type: "int", nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_JobRuns", x => x.JobRunId);
                    table.CheckConstraint("CK_JobRun_Review", "([ReviewedAtUtc] IS NULL AND [ReviewedByUserId] IS NULL AND [ReviewNote] IS NULL) OR ([ReviewedAtUtc] IS NOT NULL AND [ReviewedByUserId] IS NOT NULL AND [ReviewNote] IS NOT NULL)");
                    table.CheckConstraint("CK_JobRun_Severity", "[Severity] IN ('OK', 'WARNING', 'ERROR')");
                    table.CheckConstraint("CK_JobRun_Target", "[Target] IN ('Test', 'Dev')");
                    table.ForeignKey(
                        name: "FK_JobRuns_AppUsers_CreatedByUserId",
                        column: x => x.CreatedByUserId,
                        principalTable: "AppUsers",
                        principalColumn: "UserId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_JobRuns_AppUsers_ReviewedByUserId",
                        column: x => x.ReviewedByUserId,
                        principalTable: "AppUsers",
                        principalColumn: "UserId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_JobRuns_AppUsers_UpdatedByUserId",
                        column: x => x.UpdatedByUserId,
                        principalTable: "AppUsers",
                        principalColumn: "UserId",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_JobRuns_CreatedByUserId",
                table: "JobRuns",
                column: "CreatedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_JobRuns_JobName_StartedAtUtc",
                table: "JobRuns",
                columns: new[] { "JobName", "StartedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_JobRuns_ReviewedByUserId",
                table: "JobRuns",
                column: "ReviewedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_JobRuns_Severity_ReviewedAtUtc",
                table: "JobRuns",
                columns: new[] { "Severity", "ReviewedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_JobRuns_StartedAtUtc",
                table: "JobRuns",
                column: "StartedAtUtc");

            migrationBuilder.CreateIndex(
                name: "IX_JobRuns_UpdatedByUserId",
                table: "JobRuns",
                column: "UpdatedByUserId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "JobRuns");
        }
    }
}
