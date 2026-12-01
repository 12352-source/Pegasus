using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sls.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class JobSchedules : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "JobSchedulerStatuses",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false),
                    LastTickAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    LastTickMachine = table.Column<string>(type: "nvarchar(60)", maxLength: 60, nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedByUserId = table.Column<int>(type: "int", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedByUserId = table.Column<int>(type: "int", nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_JobSchedulerStatuses", x => x.Id);
                    table.CheckConstraint("CK_JobSchedulerStatus_OneRow", "[Id] = 1");
                    table.ForeignKey(
                        name: "FK_JobSchedulerStatuses_AppUsers_CreatedByUserId",
                        column: x => x.CreatedByUserId,
                        principalTable: "AppUsers",
                        principalColumn: "UserId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_JobSchedulerStatuses_AppUsers_UpdatedByUserId",
                        column: x => x.UpdatedByUserId,
                        principalTable: "AppUsers",
                        principalColumn: "UserId",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "JobSchedules",
                columns: table => new
                {
                    JobName = table.Column<string>(type: "varchar(20)", unicode: false, maxLength: 20, nullable: false),
                    IsEnabled = table.Column<bool>(type: "bit", nullable: false),
                    ScheduleType = table.Column<string>(type: "varchar(8)", unicode: false, maxLength: 8, nullable: false),
                    TimeOfDay = table.Column<TimeOnly>(type: "time(0)", nullable: true),
                    IntervalMinutes = table.Column<int>(type: "int", nullable: true),
                    NextDueUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    RunningSinceUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    LastStartedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    RunRequestedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    RunRequestedByUserId = table.Column<int>(type: "int", nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedByUserId = table.Column<int>(type: "int", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedByUserId = table.Column<int>(type: "int", nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_JobSchedules", x => x.JobName);
                    table.CheckConstraint("CK_JobSchedule_ScheduleType", "[ScheduleType] IN ('DAILY', 'INTERVAL')");
                    table.CheckConstraint("CK_JobSchedule_When", "([ScheduleType] = 'DAILY' AND [TimeOfDay] IS NOT NULL AND [IntervalMinutes] IS NULL) OR ([ScheduleType] = 'INTERVAL' AND [TimeOfDay] IS NULL AND [IntervalMinutes] BETWEEN 5 AND 1440)");
                    table.ForeignKey(
                        name: "FK_JobSchedules_AppUsers_CreatedByUserId",
                        column: x => x.CreatedByUserId,
                        principalTable: "AppUsers",
                        principalColumn: "UserId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_JobSchedules_AppUsers_RunRequestedByUserId",
                        column: x => x.RunRequestedByUserId,
                        principalTable: "AppUsers",
                        principalColumn: "UserId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_JobSchedules_AppUsers_UpdatedByUserId",
                        column: x => x.UpdatedByUserId,
                        principalTable: "AppUsers",
                        principalColumn: "UserId",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_JobSchedulerStatuses_CreatedByUserId",
                table: "JobSchedulerStatuses",
                column: "CreatedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_JobSchedulerStatuses_UpdatedByUserId",
                table: "JobSchedulerStatuses",
                column: "UpdatedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_JobSchedules_CreatedByUserId",
                table: "JobSchedules",
                column: "CreatedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_JobSchedules_NextDueUtc",
                table: "JobSchedules",
                column: "NextDueUtc");

            migrationBuilder.CreateIndex(
                name: "IX_JobSchedules_RunRequestedByUserId",
                table: "JobSchedules",
                column: "RunRequestedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_JobSchedules_UpdatedByUserId",
                table: "JobSchedules",
                column: "UpdatedByUserId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "JobSchedulerStatuses");

            migrationBuilder.DropTable(
                name: "JobSchedules");
        }
    }
}
