using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Academy.Infrastructure.Persistence.Migrations.Business
{
    /// <inheritdoc />
    public partial class ManualChargeIssuance : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateOnly>(
                name: "DueDate",
                table: "MonthlyCharge",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "IssueDate",
                table: "MonthlyCharge",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<uint>(
                name: "xmin",
                table: "MonthlyCharge",
                type: "xid",
                rowVersion: true,
                nullable: false,
                defaultValue: 0u);

            migrationBuilder.AddCheckConstraint(
                name: "CK_MonthlyCharge_IssueDates",
                table: "MonthlyCharge",
                sql: "(\"Status\" = 0 AND \"IssueDate\" IS NULL AND \"DueDate\" IS NULL) OR (\"Status\" IN (1, 2) AND \"IssueDate\" IS NOT NULL AND \"DueDate\" IS NOT NULL AND \"DueDate\" >= \"IssueDate\" AND NOT \"RequiresReview\")");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_MonthlyCharge_IssueDates",
                table: "MonthlyCharge");

            migrationBuilder.DropColumn(
                name: "DueDate",
                table: "MonthlyCharge");

            migrationBuilder.DropColumn(
                name: "IssueDate",
                table: "MonthlyCharge");

            migrationBuilder.DropColumn(
                name: "xmin",
                table: "MonthlyCharge");
        }
    }
}
