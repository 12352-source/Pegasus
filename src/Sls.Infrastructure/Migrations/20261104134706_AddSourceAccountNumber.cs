using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sls.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddSourceAccountNumber : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "SourceAccountNumber",
                table: "Loans",
                type: "varchar(50)",
                unicode: false,
                maxLength: 50,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Loans_SourceAgencyCode_SourceAccountNumber",
                table: "Loans",
                columns: new[] { "SourceAgencyCode", "SourceAccountNumber" },
                unique: true,
                filter: "[SourceAccountNumber] IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Loans_SourceAgencyCode_SourceAccountNumber",
                table: "Loans");

            migrationBuilder.DropColumn(
                name: "SourceAccountNumber",
                table: "Loans");
        }
    }
}
