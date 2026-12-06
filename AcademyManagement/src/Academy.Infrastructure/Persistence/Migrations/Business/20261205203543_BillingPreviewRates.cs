using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Academy.Infrastructure.Persistence.Migrations.Business
{
    /// <inheritdoc />
    public partial class BillingPreviewRates : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "TeachingServiceId",
                table: "ClassSession",
                type: "uuid",
                nullable: true);

            // Existing sessions predate the service snapshot; backfill from their tenant's group.
            migrationBuilder.Sql("""
                UPDATE "ClassSession" AS session
                SET "TeachingServiceId" = grouped."TeachingServiceId"
                FROM "ClassGroup" AS grouped
                WHERE grouped."AcademyId" = session."AcademyId" AND grouped."Id" = session."ClassGroupId"
                """);

            migrationBuilder.AlterColumn<Guid>(
                name: "TeachingServiceId",
                table: "ClassSession",
                type: "uuid",
                nullable: false,
                oldClrType: typeof(Guid),
                oldType: "uuid",
                oldNullable: true);

            migrationBuilder.CreateTable(
                name: "EnrollmentRateOverride",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    AcademyId = table.Column<Guid>(type: "uuid", nullable: false),
                    ClassGroupId = table.Column<Guid>(type: "uuid", nullable: false),
                    EnrollmentId = table.Column<Guid>(type: "uuid", nullable: false),
                    PricePerHour = table.Column<decimal>(type: "numeric(12,4)", precision: 12, scale: 4, nullable: false),
                    ValidFrom = table.Column<DateOnly>(type: "date", nullable: false),
                    ValidTo = table.Column<DateOnly>(type: "date", nullable: true),
                    Reason = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_EnrollmentRateOverride", x => x.Id);
                    table.CheckConstraint("CK_EnrollmentRateOverride_Dates", "\"ValidTo\" IS NULL OR \"ValidTo\" > \"ValidFrom\"");
                    table.CheckConstraint("CK_EnrollmentRateOverride_Price", "\"PricePerHour\" >= 0");
                    table.ForeignKey(
                        name: "FK_EnrollmentRateOverride_Enrollment_AcademyId_ClassGroupId_En~",
                        columns: x => new { x.AcademyId, x.ClassGroupId, x.EnrollmentId },
                        principalTable: "Enrollment",
                        principalColumns: new[] { "AcademyId", "ClassGroupId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ClassSession_AcademyId_TeachingServiceId",
                table: "ClassSession",
                columns: new[] { "AcademyId", "TeachingServiceId" });

            migrationBuilder.CreateIndex(
                name: "IX_EnrollmentRateOverride_AcademyId_ClassGroupId_EnrollmentId",
                table: "EnrollmentRateOverride",
                columns: new[] { "AcademyId", "ClassGroupId", "EnrollmentId" });

            migrationBuilder.CreateIndex(
                name: "IX_EnrollmentRateOverride_AcademyId_EnrollmentId_ValidFrom",
                table: "EnrollmentRateOverride",
                columns: new[] { "AcademyId", "EnrollmentId", "ValidFrom" },
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_ClassSession_TeachingService_AcademyId_TeachingServiceId",
                table: "ClassSession",
                columns: new[] { "AcademyId", "TeachingServiceId" },
                principalTable: "TeachingService",
                principalColumns: new[] { "AcademyId", "Id" },
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_ClassSession_TeachingService_AcademyId_TeachingServiceId",
                table: "ClassSession");

            migrationBuilder.DropTable(
                name: "EnrollmentRateOverride");

            migrationBuilder.DropIndex(
                name: "IX_ClassSession_AcademyId_TeachingServiceId",
                table: "ClassSession");

            migrationBuilder.DropColumn(
                name: "TeachingServiceId",
                table: "ClassSession");
        }
    }
}
