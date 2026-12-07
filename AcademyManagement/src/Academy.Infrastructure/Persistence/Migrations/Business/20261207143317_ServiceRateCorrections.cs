using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Academy.Infrastructure.Persistence.Migrations.Business
{
    /// <inheritdoc />
    public partial class ServiceRateCorrections : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_HourlyRate_AcademyId_TeachingServiceId_ValidFrom",
                table: "HourlyRate");

            migrationBuilder.AddColumn<bool>(
                name: "IsArchived",
                table: "HourlyRate",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<uint>(
                name: "xmin",
                table: "HourlyRate",
                type: "xid",
                rowVersion: true,
                nullable: false,
                defaultValue: 0u);

            migrationBuilder.CreateIndex(
                name: "IX_HourlyRate_AcademyId_TeachingServiceId_ValidFrom",
                table: "HourlyRate",
                columns: new[] { "AcademyId", "TeachingServiceId", "ValidFrom" },
                unique: true,
                filter: "NOT \"IsArchived\"");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DO $$
                BEGIN
                    IF EXISTS (SELECT 1 FROM "HourlyRate" WHERE "IsArchived") THEN
                        RAISE EXCEPTION 'Cannot remove recorded service rate history.';
                    END IF;
                END;
                $$;
                """);

            migrationBuilder.DropIndex(
                name: "IX_HourlyRate_AcademyId_TeachingServiceId_ValidFrom",
                table: "HourlyRate");

            migrationBuilder.DropColumn(
                name: "IsArchived",
                table: "HourlyRate");

            migrationBuilder.DropColumn(
                name: "xmin",
                table: "HourlyRate");

            migrationBuilder.CreateIndex(
                name: "IX_HourlyRate_AcademyId_TeachingServiceId_ValidFrom",
                table: "HourlyRate",
                columns: new[] { "AcademyId", "TeachingServiceId", "ValidFrom" },
                unique: true);
        }
    }
}
