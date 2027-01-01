using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Academy.Infrastructure.Persistence.Migrations.Business
{
    public partial class RecoveryWithdrawal : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "WithdrawnAt",
                table: "RecoveryCredit",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "WithdrawalReason",
                table: "RecoveryCredit",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "CK_RecoveryCredit_Withdrawal",
                table: "RecoveryCredit",
                sql: "(\"WithdrawnAt\" IS NULL AND \"WithdrawalReason\" IS NULL) OR (\"WithdrawnAt\" IS NOT NULL AND \"WithdrawalReason\" IS NOT NULL AND \"IsRevoked\" AND length(btrim(\"WithdrawalReason\")) > 0)");
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_RecoveryCredit_Withdrawal",
                table: "RecoveryCredit");

            migrationBuilder.DropColumn(name: "WithdrawnAt", table: "RecoveryCredit");
            migrationBuilder.DropColumn(name: "WithdrawalReason", table: "RecoveryCredit");
        }
    }
}
