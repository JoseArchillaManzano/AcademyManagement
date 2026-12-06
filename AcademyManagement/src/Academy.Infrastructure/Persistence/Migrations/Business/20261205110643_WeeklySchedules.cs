using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Academy.Infrastructure.Persistence.Migrations.Business
{
    /// <inheritdoc />
    public partial class WeeklySchedules : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ClassSchedule",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    AcademyId = table.Column<Guid>(type: "uuid", nullable: false),
                    ClassGroupId = table.Column<Guid>(type: "uuid", nullable: false),
                    TeacherId = table.Column<Guid>(type: "uuid", nullable: false),
                    ClassroomId = table.Column<Guid>(type: "uuid", nullable: true),
                    DayOfWeek = table.Column<int>(type: "integer", nullable: false),
                    StartTime = table.Column<TimeOnly>(type: "time without time zone", nullable: false),
                    EndTime = table.Column<TimeOnly>(type: "time without time zone", nullable: false),
                    Capacity = table.Column<int>(type: "integer", nullable: false),
                    ValidFrom = table.Column<DateOnly>(type: "date", nullable: false),
                    ValidTo = table.Column<DateOnly>(type: "date", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ClassSchedule", x => x.Id);
                    table.UniqueConstraint("AK_ClassSchedule_AcademyId_Id", x => new { x.AcademyId, x.Id });
                    table.CheckConstraint("CK_ClassSchedule_Capacity", "\"Capacity\" > 0");
                    table.CheckConstraint("CK_ClassSchedule_Dates", "\"ValidTo\" IS NULL OR \"ValidTo\" > \"ValidFrom\"");
                    table.CheckConstraint("CK_ClassSchedule_Day", "\"DayOfWeek\" BETWEEN 0 AND 6");
                    table.CheckConstraint("CK_ClassSchedule_Times", "\"EndTime\" > \"StartTime\"");
                    table.ForeignKey(
                        name: "FK_ClassSchedule_ClassGroup_AcademyId_ClassGroupId",
                        columns: x => new { x.AcademyId, x.ClassGroupId },
                        principalTable: "ClassGroup",
                        principalColumns: new[] { "AcademyId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ClassSchedule_Classroom_AcademyId_ClassroomId",
                        columns: x => new { x.AcademyId, x.ClassroomId },
                        principalTable: "Classroom",
                        principalColumns: new[] { "AcademyId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ClassSchedule_Teacher_AcademyId_TeacherId",
                        columns: x => new { x.AcademyId, x.TeacherId },
                        principalTable: "Teacher",
                        principalColumns: new[] { "AcademyId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ClassSchedule_AcademyId_ClassGroupId",
                table: "ClassSchedule",
                columns: new[] { "AcademyId", "ClassGroupId" });

            migrationBuilder.CreateIndex(
                name: "IX_ClassSchedule_AcademyId_ClassroomId_DayOfWeek_ValidFrom",
                table: "ClassSchedule",
                columns: new[] { "AcademyId", "ClassroomId", "DayOfWeek", "ValidFrom" });

            migrationBuilder.CreateIndex(
                name: "IX_ClassSchedule_AcademyId_TeacherId_DayOfWeek_ValidFrom",
                table: "ClassSchedule",
                columns: new[] { "AcademyId", "TeacherId", "DayOfWeek", "ValidFrom" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ClassSchedule");
        }
    }
}
