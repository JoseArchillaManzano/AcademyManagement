using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Academy.Infrastructure.Persistence.Migrations.Business
{
    /// <inheritdoc />
    public partial class ExternalCompensationRefunds : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<Guid>(
                name: "ChargeId",
                table: "CompensationApplication",
                type: "uuid",
                nullable: true,
                oldClrType: typeof(Guid),
                oldType: "uuid");

            migrationBuilder.AddColumn<int>(
                name: "RefundMethod",
                table: "CompensationApplication",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "RefundReason",
                table: "CompensationApplication",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "RefundReference",
                table: "CompensationApplication",
                type: "character varying(120)",
                maxLength: 120,
                nullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "CK_CompensationApplication_Resolution",
                table: "CompensationApplication",
                sql: "\"Amount\" > 0 AND ((\"ChargeId\" IS NOT NULL AND \"RefundMethod\" IS NULL AND \"RefundReference\" IS NULL AND \"RefundReason\" IS NULL) OR (\"ChargeId\" IS NULL AND \"RefundMethod\" IS NOT NULL AND \"RefundMethod\" IN (0, 1, 2) AND \"RefundReason\" IS NOT NULL AND length(btrim(\"RefundReason\")) > 0))");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DO $$
                BEGIN
                    IF EXISTS (SELECT 1 FROM "CompensationApplication" WHERE "RefundMethod" IS NOT NULL) THEN
                        RAISE EXCEPTION 'Cannot remove external refund support while refund history exists.';
                    END IF;
                END $$;
                """);

            migrationBuilder.DropCheckConstraint(
                name: "CK_CompensationApplication_Resolution",
                table: "CompensationApplication");

            migrationBuilder.DropColumn(
                name: "RefundMethod",
                table: "CompensationApplication");

            migrationBuilder.DropColumn(
                name: "RefundReason",
                table: "CompensationApplication");

            migrationBuilder.DropColumn(
                name: "RefundReference",
                table: "CompensationApplication");

            migrationBuilder.AlterColumn<Guid>(
                name: "ChargeId",
                table: "CompensationApplication",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"),
                oldClrType: typeof(Guid),
                oldType: "uuid",
                oldNullable: true);
        }
    }
}
