using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sls.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AccountAccessApi : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "AppUserId",
                table: "ApiClients",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "CanLoadLoans",
                table: "ApiClients",
                type: "bit",
                nullable: false,
                defaultValue: true);

            migrationBuilder.AddColumn<bool>(
                name: "CanUpdateAch",
                table: "ApiClients",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "CanUpdateContact",
                table: "ApiClients",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "CanViewAccounts",
                table: "ApiClients",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.CreateTable(
                name: "EmailChangeNotices",
                columns: table => new
                {
                    EmailChangeNoticeId = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    PersonId = table.Column<int>(type: "int", nullable: false),
                    ApiClientId = table.Column<int>(type: "int", nullable: false),
                    SendTo = table.Column<string>(type: "nvarchar(254)", maxLength: 254, nullable: false),
                    SentAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedByUserId = table.Column<int>(type: "int", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedByUserId = table.Column<int>(type: "int", nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_EmailChangeNotices", x => x.EmailChangeNoticeId);
                    table.ForeignKey(
                        name: "FK_EmailChangeNotices_ApiClients_ApiClientId",
                        column: x => x.ApiClientId,
                        principalTable: "ApiClients",
                        principalColumn: "ApiClientId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_EmailChangeNotices_AppUsers_CreatedByUserId",
                        column: x => x.CreatedByUserId,
                        principalTable: "AppUsers",
                        principalColumn: "UserId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_EmailChangeNotices_AppUsers_UpdatedByUserId",
                        column: x => x.UpdatedByUserId,
                        principalTable: "AppUsers",
                        principalColumn: "UserId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_EmailChangeNotices_People_PersonId",
                        column: x => x.PersonId,
                        principalTable: "People",
                        principalColumn: "PersonId",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "LoanAchAuthorizations",
                columns: table => new
                {
                    LoanAchAuthorizationId = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    LoanId = table.Column<int>(type: "int", nullable: false),
                    ApiClientId = table.Column<int>(type: "int", nullable: false),
                    Action = table.Column<string>(type: "varchar(6)", unicode: false, maxLength: 6, nullable: false),
                    EntryClass = table.Column<string>(type: "char(3)", unicode: false, fixedLength: true, maxLength: 3, nullable: false),
                    AuthorizedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    IpAddress = table.Column<string>(type: "varchar(45)", unicode: false, maxLength: 45, nullable: true),
                    AgreementVersion = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    RoutingNumber = table.Column<string>(type: "char(9)", unicode: false, fixedLength: true, maxLength: 9, nullable: true),
                    AccountLast4 = table.Column<string>(type: "char(4)", unicode: false, fixedLength: true, maxLength: 4, nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedByUserId = table.Column<int>(type: "int", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedByUserId = table.Column<int>(type: "int", nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LoanAchAuthorizations", x => x.LoanAchAuthorizationId);
                    table.CheckConstraint("CK_LoanAchAuthorization_Action", "[Action] IN ('SIGNUP', 'CHANGE', 'STOP')");
                    table.CheckConstraint("CK_LoanAchAuthorization_EntryClass", "[EntryClass] IN ('PPD', 'WEB', 'TEL')");
                    table.ForeignKey(
                        name: "FK_LoanAchAuthorizations_ApiClients_ApiClientId",
                        column: x => x.ApiClientId,
                        principalTable: "ApiClients",
                        principalColumn: "ApiClientId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_LoanAchAuthorizations_AppUsers_CreatedByUserId",
                        column: x => x.CreatedByUserId,
                        principalTable: "AppUsers",
                        principalColumn: "UserId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_LoanAchAuthorizations_AppUsers_UpdatedByUserId",
                        column: x => x.UpdatedByUserId,
                        principalTable: "AppUsers",
                        principalColumn: "UserId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_LoanAchAuthorizations_Loans_LoanId",
                        column: x => x.LoanId,
                        principalTable: "Loans",
                        principalColumn: "LoanId",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ApiClients_AppUserId",
                table: "ApiClients",
                column: "AppUserId",
                unique: true,
                filter: "[AppUserId] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_EmailChangeNotices_ApiClientId",
                table: "EmailChangeNotices",
                column: "ApiClientId");

            migrationBuilder.CreateIndex(
                name: "IX_EmailChangeNotices_CreatedByUserId",
                table: "EmailChangeNotices",
                column: "CreatedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_EmailChangeNotices_PersonId",
                table: "EmailChangeNotices",
                column: "PersonId");

            migrationBuilder.CreateIndex(
                name: "IX_EmailChangeNotices_SentAtUtc",
                table: "EmailChangeNotices",
                column: "SentAtUtc");

            migrationBuilder.CreateIndex(
                name: "IX_EmailChangeNotices_UpdatedByUserId",
                table: "EmailChangeNotices",
                column: "UpdatedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_LoanAchAuthorizations_ApiClientId",
                table: "LoanAchAuthorizations",
                column: "ApiClientId");

            migrationBuilder.CreateIndex(
                name: "IX_LoanAchAuthorizations_CreatedByUserId",
                table: "LoanAchAuthorizations",
                column: "CreatedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_LoanAchAuthorizations_LoanId",
                table: "LoanAchAuthorizations",
                column: "LoanId");

            migrationBuilder.CreateIndex(
                name: "IX_LoanAchAuthorizations_UpdatedByUserId",
                table: "LoanAchAuthorizations",
                column: "UpdatedByUserId");

            migrationBuilder.AddForeignKey(
                name: "FK_ApiClients_AppUsers_AppUserId",
                table: "ApiClients",
                column: "AppUserId",
                principalTable: "AppUsers",
                principalColumn: "UserId",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_ApiClients_AppUsers_AppUserId",
                table: "ApiClients");

            migrationBuilder.DropTable(
                name: "EmailChangeNotices");

            migrationBuilder.DropTable(
                name: "LoanAchAuthorizations");

            migrationBuilder.DropIndex(
                name: "IX_ApiClients_AppUserId",
                table: "ApiClients");

            migrationBuilder.DropColumn(
                name: "AppUserId",
                table: "ApiClients");

            migrationBuilder.DropColumn(
                name: "CanLoadLoans",
                table: "ApiClients");

            migrationBuilder.DropColumn(
                name: "CanUpdateAch",
                table: "ApiClients");

            migrationBuilder.DropColumn(
                name: "CanUpdateContact",
                table: "ApiClients");

            migrationBuilder.DropColumn(
                name: "CanViewAccounts",
                table: "ApiClients");
        }
    }
}
