using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sls.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddNachaAndLoanSource : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Loans_SourceLoanId",
                table: "Loans");

            migrationBuilder.AddColumn<string>(
                name: "SourceAgencyCode",
                table: "Loans",
                type: "varchar(10)",
                unicode: false,
                maxLength: 10,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<byte>(
                name: "AchDebitDaysBeforeDue",
                table: "LoanPrograms",
                type: "tinyint",
                nullable: false,
                defaultValue: (byte)0);

            migrationBuilder.AddColumn<bool>(
                name: "AchBalancedFile",
                table: "Lenders",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "AchCompanyDiscretionaryData",
                table: "Lenders",
                type: "varchar(20)",
                unicode: false,
                maxLength: 20,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "AchCompanyEntryDescription",
                table: "Lenders",
                type: "varchar(10)",
                unicode: false,
                maxLength: 10,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "AchCompanyId",
                table: "Lenders",
                type: "varchar(10)",
                unicode: false,
                maxLength: 10,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "AchCompanyName",
                table: "Lenders",
                type: "varchar(16)",
                unicode: false,
                maxLength: 16,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "AchImmediateDestination",
                table: "Lenders",
                type: "char(9)",
                unicode: false,
                fixedLength: true,
                maxLength: 9,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "AchImmediateDestinationName",
                table: "Lenders",
                type: "varchar(23)",
                unicode: false,
                maxLength: 23,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "AchImmediateOrigin",
                table: "Lenders",
                type: "varchar(10)",
                unicode: false,
                maxLength: 10,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "AchImmediateOriginName",
                table: "Lenders",
                type: "varchar(23)",
                unicode: false,
                maxLength: 23,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "AchOriginatingDfiId",
                table: "Lenders",
                type: "char(8)",
                unicode: false,
                fixedLength: true,
                maxLength: 8,
                nullable: true);

            migrationBuilder.AddColumn<byte>(
                name: "AchPrenoteWaitDays",
                table: "Lenders",
                type: "tinyint",
                nullable: false,
                defaultValue: (byte)3);

            migrationBuilder.AddColumn<bool>(
                name: "AchSendPrenotes",
                table: "Lenders",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "AchServiceClassCode",
                table: "Lenders",
                type: "char(3)",
                unicode: false,
                fixedLength: true,
                maxLength: 3,
                nullable: false,
                defaultValue: "225");

            migrationBuilder.AddColumn<string>(
                name: "AchStandardEntryClass",
                table: "Lenders",
                type: "char(3)",
                unicode: false,
                fixedLength: true,
                maxLength: 3,
                nullable: false,
                defaultValue: "PPD");

            migrationBuilder.AddColumn<string>(
                name: "AgencyCode",
                table: "ApiClients",
                type: "varchar(10)",
                unicode: false,
                maxLength: 10,
                nullable: false,
                defaultValue: "");

            // R-29: keys and loans from before agencies existed were development test data.
            migrationBuilder.Sql("UPDATE ApiClients SET AgencyCode = 'DEV' WHERE AgencyCode = '';");
            migrationBuilder.Sql("UPDATE Loans SET SourceAgencyCode = 'DEV' WHERE SourceAgencyCode = '';");

            migrationBuilder.CreateIndex(
                name: "IX_Loans_SourceAgencyCode_SourceLoanId",
                table: "Loans",
                columns: new[] { "SourceAgencyCode", "SourceLoanId" },
                unique: true);

            migrationBuilder.AddCheckConstraint(
                name: "CK_LoanProgram_AchDebitDaysBeforeDue",
                table: "LoanPrograms",
                sql: "[AchDebitDaysBeforeDue] <= 15");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Lender_AchPrenoteWaitDays",
                table: "Lenders",
                sql: "[AchPrenoteWaitDays] BETWEEN 3 AND 30");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Lender_AchServiceClassCode",
                table: "Lenders",
                sql: "[AchServiceClassCode] IN ('200', '220', '225')");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Lender_AchStandardEntryClass",
                table: "Lenders",
                sql: "[AchStandardEntryClass] IN ('PPD', 'WEB', 'TEL')");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Loans_SourceAgencyCode_SourceLoanId",
                table: "Loans");

            migrationBuilder.DropCheckConstraint(
                name: "CK_LoanProgram_AchDebitDaysBeforeDue",
                table: "LoanPrograms");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Lender_AchPrenoteWaitDays",
                table: "Lenders");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Lender_AchServiceClassCode",
                table: "Lenders");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Lender_AchStandardEntryClass",
                table: "Lenders");

            migrationBuilder.DropColumn(
                name: "SourceAgencyCode",
                table: "Loans");

            migrationBuilder.DropColumn(
                name: "AchDebitDaysBeforeDue",
                table: "LoanPrograms");

            migrationBuilder.DropColumn(
                name: "AchBalancedFile",
                table: "Lenders");

            migrationBuilder.DropColumn(
                name: "AchCompanyDiscretionaryData",
                table: "Lenders");

            migrationBuilder.DropColumn(
                name: "AchCompanyEntryDescription",
                table: "Lenders");

            migrationBuilder.DropColumn(
                name: "AchCompanyId",
                table: "Lenders");

            migrationBuilder.DropColumn(
                name: "AchCompanyName",
                table: "Lenders");

            migrationBuilder.DropColumn(
                name: "AchImmediateDestination",
                table: "Lenders");

            migrationBuilder.DropColumn(
                name: "AchImmediateDestinationName",
                table: "Lenders");

            migrationBuilder.DropColumn(
                name: "AchImmediateOrigin",
                table: "Lenders");

            migrationBuilder.DropColumn(
                name: "AchImmediateOriginName",
                table: "Lenders");

            migrationBuilder.DropColumn(
                name: "AchOriginatingDfiId",
                table: "Lenders");

            migrationBuilder.DropColumn(
                name: "AchPrenoteWaitDays",
                table: "Lenders");

            migrationBuilder.DropColumn(
                name: "AchSendPrenotes",
                table: "Lenders");

            migrationBuilder.DropColumn(
                name: "AchServiceClassCode",
                table: "Lenders");

            migrationBuilder.DropColumn(
                name: "AchStandardEntryClass",
                table: "Lenders");

            migrationBuilder.DropColumn(
                name: "AgencyCode",
                table: "ApiClients");

            migrationBuilder.CreateIndex(
                name: "IX_Loans_SourceLoanId",
                table: "Loans",
                column: "SourceLoanId",
                unique: true);
        }
    }
}
