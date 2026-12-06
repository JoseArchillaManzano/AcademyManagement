using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Academy.Infrastructure.Persistence.Migrations.Business
{
    /// <inheritdoc />
    public partial class SessionGeneration : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ClassSession",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    AcademyId = table.Column<Guid>(type: "uuid", nullable: false),
                    ClassGroupId = table.Column<Guid>(type: "uuid", nullable: false),
                    ClassScheduleId = table.Column<Guid>(type: "uuid", nullable: false),
                    OriginDate = table.Column<DateOnly>(type: "date", nullable: false),
                    TeacherId = table.Column<Guid>(type: "uuid", nullable: false),
                    ClassroomId = table.Column<Guid>(type: "uuid", nullable: true),
                    StartsAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    EndsAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    Capacity = table.Column<int>(type: "integer", nullable: false),
                    Status = table.Column<int>(type: "integer", nullable: false),
                    IsBillable = table.Column<bool>(type: "boolean", nullable: false),
                    IsTeacherPayable = table.Column<bool>(type: "boolean", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ClassSession", x => x.Id);
                    table.UniqueConstraint("AK_ClassSession_AcademyId_ClassGroupId_Id", x => new { x.AcademyId, x.ClassGroupId, x.Id });
                    table.CheckConstraint("CK_ClassSession_Capacity", "\"Capacity\" > 0");
                    table.CheckConstraint("CK_ClassSession_Status", "\"Status\" IN (0, 1)");
                    table.CheckConstraint("CK_ClassSession_Times", "\"EndsAt\" > \"StartsAt\"");
                    table.ForeignKey(
                        name: "FK_ClassSession_ClassGroup_AcademyId_ClassGroupId",
                        columns: x => new { x.AcademyId, x.ClassGroupId },
                        principalTable: "ClassGroup",
                        principalColumns: new[] { "AcademyId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ClassSession_ClassSchedule_AcademyId_ClassGroupId_ClassSche~",
                        columns: x => new { x.AcademyId, x.ClassGroupId, x.ClassScheduleId },
                        principalTable: "ClassSchedule",
                        principalColumns: new[] { "AcademyId", "ClassGroupId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ClassSession_Classroom_AcademyId_ClassroomId",
                        columns: x => new { x.AcademyId, x.ClassroomId },
                        principalTable: "Classroom",
                        principalColumns: new[] { "AcademyId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ClassSession_Teacher_AcademyId_TeacherId",
                        columns: x => new { x.AcademyId, x.TeacherId },
                        principalTable: "Teacher",
                        principalColumns: new[] { "AcademyId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "SessionParticipant",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    AcademyId = table.Column<Guid>(type: "uuid", nullable: false),
                    ClassGroupId = table.Column<Guid>(type: "uuid", nullable: false),
                    ClassSessionId = table.Column<Guid>(type: "uuid", nullable: false),
                    StudentId = table.Column<Guid>(type: "uuid", nullable: false),
                    EnrollmentId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SessionParticipant", x => x.Id);
                    table.ForeignKey(
                        name: "FK_SessionParticipant_ClassSession_AcademyId_ClassGroupId_Clas~",
                        columns: x => new { x.AcademyId, x.ClassGroupId, x.ClassSessionId },
                        principalTable: "ClassSession",
                        principalColumns: new[] { "AcademyId", "ClassGroupId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_SessionParticipant_Enrollment_AcademyId_ClassGroupId_Enroll~",
                        columns: x => new { x.AcademyId, x.ClassGroupId, x.EnrollmentId },
                        principalTable: "Enrollment",
                        principalColumns: new[] { "AcademyId", "ClassGroupId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_SessionParticipant_Student_AcademyId_StudentId",
                        columns: x => new { x.AcademyId, x.StudentId },
                        principalTable: "Student",
                        principalColumns: new[] { "AcademyId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ClassSession_AcademyId_ClassGroupId_ClassScheduleId",
                table: "ClassSession",
                columns: new[] { "AcademyId", "ClassGroupId", "ClassScheduleId" });

            migrationBuilder.CreateIndex(
                name: "IX_ClassSession_AcademyId_ClassGroupId_StartsAt",
                table: "ClassSession",
                columns: new[] { "AcademyId", "ClassGroupId", "StartsAt" });

            migrationBuilder.CreateIndex(
                name: "IX_ClassSession_AcademyId_ClassroomId",
                table: "ClassSession",
                columns: new[] { "AcademyId", "ClassroomId" });

            migrationBuilder.CreateIndex(
                name: "IX_ClassSession_AcademyId_ClassScheduleId_OriginDate",
                table: "ClassSession",
                columns: new[] { "AcademyId", "ClassScheduleId", "OriginDate" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ClassSession_AcademyId_OriginDate",
                table: "ClassSession",
                columns: new[] { "AcademyId", "OriginDate" });

            migrationBuilder.CreateIndex(
                name: "IX_ClassSession_AcademyId_TeacherId_StartsAt",
                table: "ClassSession",
                columns: new[] { "AcademyId", "TeacherId", "StartsAt" });

            migrationBuilder.CreateIndex(
                name: "IX_SessionParticipant_AcademyId_ClassGroupId_ClassSessionId",
                table: "SessionParticipant",
                columns: new[] { "AcademyId", "ClassGroupId", "ClassSessionId" });

            migrationBuilder.CreateIndex(
                name: "IX_SessionParticipant_AcademyId_ClassGroupId_EnrollmentId",
                table: "SessionParticipant",
                columns: new[] { "AcademyId", "ClassGroupId", "EnrollmentId" });

            migrationBuilder.CreateIndex(
                name: "IX_SessionParticipant_AcademyId_ClassSessionId_StudentId",
                table: "SessionParticipant",
                columns: new[] { "AcademyId", "ClassSessionId", "StudentId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_SessionParticipant_AcademyId_StudentId",
                table: "SessionParticipant",
                columns: new[] { "AcademyId", "StudentId" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "SessionParticipant");

            migrationBuilder.DropTable(
                name: "ClassSession");
        }
    }
}
