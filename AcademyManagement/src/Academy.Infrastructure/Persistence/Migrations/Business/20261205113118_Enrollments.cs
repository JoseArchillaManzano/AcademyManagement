using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Academy.Infrastructure.Persistence.Migrations.Business
{
    /// <inheritdoc />
    public partial class Enrollments : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_ClassSchedule_AcademyId_ClassGroupId",
                table: "ClassSchedule");

            migrationBuilder.AddUniqueConstraint(
                name: "AK_ClassSchedule_AcademyId_ClassGroupId_Id",
                table: "ClassSchedule",
                columns: new[] { "AcademyId", "ClassGroupId", "Id" });

            migrationBuilder.CreateTable(
                name: "Enrollment",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    AcademyId = table.Column<Guid>(type: "uuid", nullable: false),
                    StudentId = table.Column<Guid>(type: "uuid", nullable: false),
                    ClassGroupId = table.Column<Guid>(type: "uuid", nullable: false),
                    StartDate = table.Column<DateOnly>(type: "date", nullable: false),
                    EndDate = table.Column<DateOnly>(type: "date", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Enrollment", x => x.Id);
                    table.UniqueConstraint("AK_Enrollment_AcademyId_ClassGroupId_Id", x => new { x.AcademyId, x.ClassGroupId, x.Id });
                    table.CheckConstraint("CK_Enrollment_Dates", "\"EndDate\" IS NULL OR \"EndDate\" > \"StartDate\"");
                    table.ForeignKey(
                        name: "FK_Enrollment_ClassGroup_AcademyId_ClassGroupId",
                        columns: x => new { x.AcademyId, x.ClassGroupId },
                        principalTable: "ClassGroup",
                        principalColumns: new[] { "AcademyId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Enrollment_Student_AcademyId_StudentId",
                        columns: x => new { x.AcademyId, x.StudentId },
                        principalTable: "Student",
                        principalColumns: new[] { "AcademyId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "EnrollmentSchedule",
                columns: table => new
                {
                    AcademyId = table.Column<Guid>(type: "uuid", nullable: false),
                    EnrollmentId = table.Column<Guid>(type: "uuid", nullable: false),
                    ClassScheduleId = table.Column<Guid>(type: "uuid", nullable: false),
                    ValidFrom = table.Column<DateOnly>(type: "date", nullable: false),
                    ClassGroupId = table.Column<Guid>(type: "uuid", nullable: false),
                    ValidTo = table.Column<DateOnly>(type: "date", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_EnrollmentSchedule", x => new { x.AcademyId, x.EnrollmentId, x.ClassScheduleId, x.ValidFrom });
                    table.CheckConstraint("CK_EnrollmentSchedule_Dates", "\"ValidTo\" IS NULL OR \"ValidTo\" > \"ValidFrom\"");
                    table.ForeignKey(
                        name: "FK_EnrollmentSchedule_ClassSchedule_AcademyId_ClassGroupId_Cla~",
                        columns: x => new { x.AcademyId, x.ClassGroupId, x.ClassScheduleId },
                        principalTable: "ClassSchedule",
                        principalColumns: new[] { "AcademyId", "ClassGroupId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_EnrollmentSchedule_Enrollment_AcademyId_ClassGroupId_Enroll~",
                        columns: x => new { x.AcademyId, x.ClassGroupId, x.EnrollmentId },
                        principalTable: "Enrollment",
                        principalColumns: new[] { "AcademyId", "ClassGroupId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Enrollment_AcademyId_StudentId_ClassGroupId_StartDate",
                table: "Enrollment",
                columns: new[] { "AcademyId", "StudentId", "ClassGroupId", "StartDate" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_EnrollmentSchedule_AcademyId_ClassGroupId_ClassScheduleId",
                table: "EnrollmentSchedule",
                columns: new[] { "AcademyId", "ClassGroupId", "ClassScheduleId" });

            migrationBuilder.CreateIndex(
                name: "IX_EnrollmentSchedule_AcademyId_ClassGroupId_EnrollmentId",
                table: "EnrollmentSchedule",
                columns: new[] { "AcademyId", "ClassGroupId", "EnrollmentId" });

            migrationBuilder.CreateIndex(
                name: "IX_EnrollmentSchedule_AcademyId_ClassScheduleId_ValidFrom",
                table: "EnrollmentSchedule",
                columns: new[] { "AcademyId", "ClassScheduleId", "ValidFrom" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "EnrollmentSchedule");

            migrationBuilder.DropTable(
                name: "Enrollment");

            migrationBuilder.DropUniqueConstraint(
                name: "AK_ClassSchedule_AcademyId_ClassGroupId_Id",
                table: "ClassSchedule");

            migrationBuilder.CreateIndex(
                name: "IX_ClassSchedule_AcademyId_ClassGroupId",
                table: "ClassSchedule",
                columns: new[] { "AcademyId", "ClassGroupId" });
        }
    }
}
