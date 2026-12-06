using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Academy.Infrastructure.Persistence.Migrations.Business
{
    /// <inheritdoc />
    public partial class RecoveryReviewResolution : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_RecoveryBooking_AcademyId_CreditId",
                table: "RecoveryBooking");

            migrationBuilder.DropCheckConstraint(
                name: "CK_RecoveryBooking_Status",
                table: "RecoveryBooking");

            migrationBuilder.AddColumn<string>(
                name: "DenialReason",
                table: "RecoveryBooking",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_RecoveryBooking_AcademyId_CreditId",
                table: "RecoveryBooking",
                columns: new[] { "AcademyId", "CreditId" },
                unique: true,
                filter: "\"Status\" IN (0, 1, 3, 5)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_RecoveryBooking_DenialReason",
                table: "RecoveryBooking",
                sql: "(\"Status\" = 5 AND \"DenialReason\" IS NOT NULL AND length(btrim(\"DenialReason\")) > 0) OR (\"Status\" <> 5 AND \"DenialReason\" IS NULL)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_RecoveryBooking_Status",
                table: "RecoveryBooking",
                sql: "\"Status\" IN (0, 1, 2, 3, 4, 5)");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DO $$
                BEGIN
                    IF EXISTS (SELECT 1 FROM "RecoveryBooking" WHERE "Status" = 5) THEN
                        RAISE EXCEPTION 'Cannot remove recovery resolution while recorded denials exist';
                    END IF;
                END $$;
                """);
            migrationBuilder.DropIndex(
                name: "IX_RecoveryBooking_AcademyId_CreditId",
                table: "RecoveryBooking");

            migrationBuilder.DropCheckConstraint(
                name: "CK_RecoveryBooking_DenialReason",
                table: "RecoveryBooking");

            migrationBuilder.DropCheckConstraint(
                name: "CK_RecoveryBooking_Status",
                table: "RecoveryBooking");

            migrationBuilder.DropColumn(
                name: "DenialReason",
                table: "RecoveryBooking");

            migrationBuilder.CreateIndex(
                name: "IX_RecoveryBooking_AcademyId_CreditId",
                table: "RecoveryBooking",
                columns: new[] { "AcademyId", "CreditId" },
                unique: true,
                filter: "\"Status\" IN (0, 1, 3)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_RecoveryBooking_Status",
                table: "RecoveryBooking",
                sql: "\"Status\" IN (0, 1, 2, 3, 4)");
        }
    }
}
