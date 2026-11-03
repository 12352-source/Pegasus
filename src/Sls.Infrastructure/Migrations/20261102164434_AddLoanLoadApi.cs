using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sls.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddLoanLoadApi : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ApiClients",
                columns: table => new
                {
                    ApiClientId = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Name = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    KeyHash = table.Column<byte[]>(type: "binary(32)", fixedLength: true, maxLength: 32, nullable: false),
                    KeyPrefix = table.Column<string>(type: "varchar(12)", unicode: false, maxLength: 12, nullable: false),
                    IsActive = table.Column<bool>(type: "bit", nullable: false),
                    LastUsedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedByUserId = table.Column<int>(type: "int", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedByUserId = table.Column<int>(type: "int", nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ApiClients", x => x.ApiClientId);
                    table.ForeignKey(
                        name: "FK_ApiClients_AppUsers_CreatedByUserId",
                        column: x => x.CreatedByUserId,
                        principalTable: "AppUsers",
                        principalColumn: "UserId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ApiClients_AppUsers_UpdatedByUserId",
                        column: x => x.UpdatedByUserId,
                        principalTable: "AppUsers",
                        principalColumn: "UserId",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "LoanLoadBatches",
                columns: table => new
                {
                    LoanLoadBatchId = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    BatchId = table.Column<string>(type: "varchar(50)", unicode: false, maxLength: 50, nullable: false),
                    ApiClientId = table.Column<int>(type: "int", nullable: false),
                    ReceivedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CompletedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    ReceivedCount = table.Column<int>(type: "int", nullable: false),
                    LoadedCount = table.Column<int>(type: "int", nullable: false),
                    DuplicateCount = table.Column<int>(type: "int", nullable: false),
                    RejectedCount = table.Column<int>(type: "int", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedByUserId = table.Column<int>(type: "int", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedByUserId = table.Column<int>(type: "int", nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LoanLoadBatches", x => x.LoanLoadBatchId);
                    table.ForeignKey(
                        name: "FK_LoanLoadBatches_ApiClients_ApiClientId",
                        column: x => x.ApiClientId,
                        principalTable: "ApiClients",
                        principalColumn: "ApiClientId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_LoanLoadBatches_AppUsers_CreatedByUserId",
                        column: x => x.CreatedByUserId,
                        principalTable: "AppUsers",
                        principalColumn: "UserId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_LoanLoadBatches_AppUsers_UpdatedByUserId",
                        column: x => x.UpdatedByUserId,
                        principalTable: "AppUsers",
                        principalColumn: "UserId",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "LoanLoadResults",
                columns: table => new
                {
                    LoanLoadResultId = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    LoanLoadBatchId = table.Column<int>(type: "int", nullable: false),
                    Position = table.Column<int>(type: "int", nullable: false),
                    SourceLoanId = table.Column<string>(type: "varchar(50)", unicode: false, maxLength: 50, nullable: false),
                    Status = table.Column<string>(type: "varchar(10)", unicode: false, maxLength: 10, nullable: false),
                    LoanId = table.Column<int>(type: "int", nullable: true),
                    Errors = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedByUserId = table.Column<int>(type: "int", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedByUserId = table.Column<int>(type: "int", nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LoanLoadResults", x => x.LoanLoadResultId);
                    table.CheckConstraint("CK_LoanLoadResult_Status", "[Status] IN ('LOADED', 'DUPLICATE', 'REJECTED')");
                    table.ForeignKey(
                        name: "FK_LoanLoadResults_AppUsers_CreatedByUserId",
                        column: x => x.CreatedByUserId,
                        principalTable: "AppUsers",
                        principalColumn: "UserId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_LoanLoadResults_AppUsers_UpdatedByUserId",
                        column: x => x.UpdatedByUserId,
                        principalTable: "AppUsers",
                        principalColumn: "UserId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_LoanLoadResults_LoanLoadBatches_LoanLoadBatchId",
                        column: x => x.LoanLoadBatchId,
                        principalTable: "LoanLoadBatches",
                        principalColumn: "LoanLoadBatchId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_LoanLoadResults_Loans_LoanId",
                        column: x => x.LoanId,
                        principalTable: "Loans",
                        principalColumn: "LoanId",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ApiClients_CreatedByUserId",
                table: "ApiClients",
                column: "CreatedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_ApiClients_KeyHash",
                table: "ApiClients",
                column: "KeyHash",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ApiClients_Name",
                table: "ApiClients",
                column: "Name",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ApiClients_UpdatedByUserId",
                table: "ApiClients",
                column: "UpdatedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_LoanLoadBatches_ApiClientId",
                table: "LoanLoadBatches",
                column: "ApiClientId");

            migrationBuilder.CreateIndex(
                name: "IX_LoanLoadBatches_BatchId",
                table: "LoanLoadBatches",
                column: "BatchId");

            migrationBuilder.CreateIndex(
                name: "IX_LoanLoadBatches_CreatedByUserId",
                table: "LoanLoadBatches",
                column: "CreatedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_LoanLoadBatches_ReceivedAtUtc",
                table: "LoanLoadBatches",
                column: "ReceivedAtUtc");

            migrationBuilder.CreateIndex(
                name: "IX_LoanLoadBatches_UpdatedByUserId",
                table: "LoanLoadBatches",
                column: "UpdatedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_LoanLoadResults_CreatedByUserId",
                table: "LoanLoadResults",
                column: "CreatedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_LoanLoadResults_LoanId",
                table: "LoanLoadResults",
                column: "LoanId");

            migrationBuilder.CreateIndex(
                name: "IX_LoanLoadResults_LoanLoadBatchId",
                table: "LoanLoadResults",
                column: "LoanLoadBatchId");

            migrationBuilder.CreateIndex(
                name: "IX_LoanLoadResults_SourceLoanId",
                table: "LoanLoadResults",
                column: "SourceLoanId");

            migrationBuilder.CreateIndex(
                name: "IX_LoanLoadResults_UpdatedByUserId",
                table: "LoanLoadResults",
                column: "UpdatedByUserId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "LoanLoadResults");

            migrationBuilder.DropTable(
                name: "LoanLoadBatches");

            migrationBuilder.DropTable(
                name: "ApiClients");
        }
    }
}
