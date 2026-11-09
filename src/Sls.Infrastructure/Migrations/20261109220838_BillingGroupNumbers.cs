using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sls.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class BillingGroupNumbers : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_BillingGroups_PersonId",
                table: "BillingGroups");

            migrationBuilder.AddColumn<byte>(
                name: "GroupNumber",
                table: "BillingGroups",
                type: "tinyint",
                nullable: false,
                defaultValue: (byte)0);

            // Q-106: the groups on file get the borrower's numbers 50, 51... in the order they were made. (The check below allows up
            // to 99, so a borrower with more than 25 groups, which can't happen yet, is still numbered; staff move loans to tidy it.)
            // (EXEC, so the statement is compiled after the column exists even when the migration is scripted into one batch.)
            migrationBuilder.Sql(@"
                EXEC(N'UPDATE g SET g.GroupNumber = 49 + n.Rank
                FROM BillingGroups g
                JOIN (SELECT BillingGroupId, ROW_NUMBER() OVER (PARTITION BY PersonId ORDER BY BillingGroupId) AS Rank FROM BillingGroups) n
                  ON n.BillingGroupId = g.BillingGroupId');");

            migrationBuilder.CreateIndex(
                name: "IX_BillingGroups_PersonId_GroupNumber",
                table: "BillingGroups",
                columns: new[] { "PersonId", "GroupNumber" },
                unique: true);

            migrationBuilder.AddCheckConstraint(
                name: "CK_BillingGroup_GroupNumber",
                table: "BillingGroups",
                sql: "[GroupNumber] BETWEEN 50 AND 99");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_BillingGroups_PersonId_GroupNumber",
                table: "BillingGroups");

            migrationBuilder.DropCheckConstraint(
                name: "CK_BillingGroup_GroupNumber",
                table: "BillingGroups");

            migrationBuilder.DropColumn(
                name: "GroupNumber",
                table: "BillingGroups");

            migrationBuilder.CreateIndex(
                name: "IX_BillingGroups_PersonId",
                table: "BillingGroups",
                column: "PersonId");
        }
    }
}
