using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sls.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddProgramInterestRate : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<decimal>(
                name: "FixedInterestRate",
                table: "LoanPrograms",
                type: "decimal(9,6)",
                precision: 9,
                scale: 6,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "VariableRateScheduleId",
                table: "LoanPrograms",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_LoanPrograms_VariableRateScheduleId",
                table: "LoanPrograms",
                column: "VariableRateScheduleId");

            migrationBuilder.AddCheckConstraint(
                name: "CK_LoanProgram_FixedInterestRate",
                table: "LoanPrograms",
                sql: "[FixedInterestRate] IS NULL OR [FixedInterestRate] >= 0");

            migrationBuilder.AddCheckConstraint(
                name: "CK_LoanProgram_RateSource",
                table: "LoanPrograms",
                sql: "[FixedInterestRate] IS NULL OR [VariableRateScheduleId] IS NULL");

            migrationBuilder.AddForeignKey(
                name: "FK_LoanPrograms_VariableRateSchedules_VariableRateScheduleId",
                table: "LoanPrograms",
                column: "VariableRateScheduleId",
                principalTable: "VariableRateSchedules",
                principalColumn: "VariableRateScheduleId",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_LoanPrograms_VariableRateSchedules_VariableRateScheduleId",
                table: "LoanPrograms");

            migrationBuilder.DropIndex(
                name: "IX_LoanPrograms_VariableRateScheduleId",
                table: "LoanPrograms");

            migrationBuilder.DropCheckConstraint(
                name: "CK_LoanProgram_FixedInterestRate",
                table: "LoanPrograms");

            migrationBuilder.DropCheckConstraint(
                name: "CK_LoanProgram_RateSource",
                table: "LoanPrograms");

            migrationBuilder.DropColumn(
                name: "FixedInterestRate",
                table: "LoanPrograms");

            migrationBuilder.DropColumn(
                name: "VariableRateScheduleId",
                table: "LoanPrograms");
        }
    }
}
