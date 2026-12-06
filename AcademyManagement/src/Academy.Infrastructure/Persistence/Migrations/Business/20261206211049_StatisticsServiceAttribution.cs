using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Academy.Infrastructure.Persistence.Migrations.Business
{
    /// <inheritdoc />
    public partial class StatisticsServiceAttribution : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "TeachingServiceId",
                table: "TeacherSettlementLine",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "TeachingServiceId",
                table: "ChargeLine",
                type: "uuid",
                nullable: true);

            migrationBuilder.Sql("""
                UPDATE "TeacherSettlementLine" AS line
                SET "TeachingServiceId" = session."TeachingServiceId"
                FROM "ClassSession" AS session
                WHERE session."AcademyId" = line."AcademyId" AND session."Id" = line."ClassSessionId";

                UPDATE "ChargeLine" AS line
                SET "TeachingServiceId" = session."TeachingServiceId"
                FROM "ClassSession" AS session
                WHERE session."AcademyId" = line."AcademyId" AND session."Id" = line."ClassSessionId";
                """);

            migrationBuilder.AlterColumn<Guid>(
                name: "TeachingServiceId",
                table: "TeacherSettlementLine",
                type: "uuid",
                nullable: false,
                oldClrType: typeof(Guid),
                oldType: "uuid",
                oldNullable: true);

            migrationBuilder.AlterColumn<Guid>(
                name: "TeachingServiceId",
                table: "ChargeLine",
                type: "uuid",
                nullable: false,
                oldClrType: typeof(Guid),
                oldType: "uuid",
                oldNullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_TeacherSettlementLine_AcademyId_TeachingServiceId",
                table: "TeacherSettlementLine",
                columns: new[] { "AcademyId", "TeachingServiceId" });

            migrationBuilder.CreateIndex(
                name: "IX_ChargeLine_AcademyId_TeachingServiceId",
                table: "ChargeLine",
                columns: new[] { "AcademyId", "TeachingServiceId" });

            migrationBuilder.AddForeignKey(
                name: "FK_ChargeLine_TeachingService_AcademyId_TeachingServiceId",
                table: "ChargeLine",
                columns: new[] { "AcademyId", "TeachingServiceId" },
                principalTable: "TeachingService",
                principalColumns: new[] { "AcademyId", "Id" },
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_TeacherSettlementLine_TeachingService_AcademyId_TeachingSer~",
                table: "TeacherSettlementLine",
                columns: new[] { "AcademyId", "TeachingServiceId" },
                principalTable: "TeachingService",
                principalColumns: new[] { "AcademyId", "Id" },
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_ChargeLine_TeachingService_AcademyId_TeachingServiceId",
                table: "ChargeLine");

            migrationBuilder.DropForeignKey(
                name: "FK_TeacherSettlementLine_TeachingService_AcademyId_TeachingSer~",
                table: "TeacherSettlementLine");

            migrationBuilder.DropIndex(
                name: "IX_TeacherSettlementLine_AcademyId_TeachingServiceId",
                table: "TeacherSettlementLine");

            migrationBuilder.DropIndex(
                name: "IX_ChargeLine_AcademyId_TeachingServiceId",
                table: "ChargeLine");

            migrationBuilder.DropColumn(
                name: "TeachingServiceId",
                table: "TeacherSettlementLine");

            migrationBuilder.DropColumn(
                name: "TeachingServiceId",
                table: "ChargeLine");
        }
    }
}
