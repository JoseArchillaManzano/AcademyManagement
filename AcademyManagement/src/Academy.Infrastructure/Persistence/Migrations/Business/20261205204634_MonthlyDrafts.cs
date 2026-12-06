using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Academy.Infrastructure.Persistence.Migrations.Business
{
    /// <inheritdoc />
    public partial class MonthlyDrafts : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "MonthlyCharge",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    AcademyId = table.Column<Guid>(type: "uuid", nullable: false),
                    StudentId = table.Column<Guid>(type: "uuid", nullable: false),
                    Year = table.Column<int>(type: "integer", nullable: false),
                    Month = table.Column<int>(type: "integer", nullable: false),
                    Status = table.Column<int>(type: "integer", nullable: false),
                    RequiresReview = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MonthlyCharge", x => x.Id);
                    table.UniqueConstraint("AK_MonthlyCharge_AcademyId_Id", x => new { x.AcademyId, x.Id });
                    table.CheckConstraint("CK_MonthlyCharge_Period", "\"Year\" BETWEEN 1 AND 9999 AND \"Month\" BETWEEN 1 AND 12");
                    table.CheckConstraint("CK_MonthlyCharge_Status", "\"Status\" IN (0, 1, 2)");
                    table.ForeignKey(
                        name: "FK_MonthlyCharge_Student_AcademyId_StudentId",
                        columns: x => new { x.AcademyId, x.StudentId },
                        principalTable: "Student",
                        principalColumns: new[] { "AcademyId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ChargeLine",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    AcademyId = table.Column<Guid>(type: "uuid", nullable: false),
                    MonthlyChargeId = table.Column<Guid>(type: "uuid", nullable: false),
                    ClassGroupId = table.Column<Guid>(type: "uuid", nullable: false),
                    EnrollmentId = table.Column<Guid>(type: "uuid", nullable: false),
                    ClassSessionId = table.Column<Guid>(type: "uuid", nullable: false),
                    SessionDate = table.Column<DateOnly>(type: "date", nullable: false),
                    BillableMinutes = table.Column<int>(type: "integer", nullable: false),
                    HourlyRate = table.Column<decimal>(type: "numeric(12,4)", precision: 12, scale: 4, nullable: false),
                    Amount = table.Column<decimal>(type: "numeric(14,2)", precision: 14, scale: 2, nullable: false),
                    Description = table.Column<string>(type: "character varying(250)", maxLength: 250, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ChargeLine", x => x.Id);
                    table.CheckConstraint("CK_ChargeLine_Amounts", "\"BillableMinutes\" > 0 AND \"HourlyRate\" >= 0 AND \"Amount\" >= 0");
                    table.ForeignKey(
                        name: "FK_ChargeLine_ClassSession_AcademyId_ClassGroupId_ClassSession~",
                        columns: x => new { x.AcademyId, x.ClassGroupId, x.ClassSessionId },
                        principalTable: "ClassSession",
                        principalColumns: new[] { "AcademyId", "ClassGroupId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ChargeLine_Enrollment_AcademyId_ClassGroupId_EnrollmentId",
                        columns: x => new { x.AcademyId, x.ClassGroupId, x.EnrollmentId },
                        principalTable: "Enrollment",
                        principalColumns: new[] { "AcademyId", "ClassGroupId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ChargeLine_MonthlyCharge_AcademyId_MonthlyChargeId",
                        columns: x => new { x.AcademyId, x.MonthlyChargeId },
                        principalTable: "MonthlyCharge",
                        principalColumns: new[] { "AcademyId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ChargeLine_AcademyId_ClassGroupId_ClassSessionId",
                table: "ChargeLine",
                columns: new[] { "AcademyId", "ClassGroupId", "ClassSessionId" });

            migrationBuilder.CreateIndex(
                name: "IX_ChargeLine_AcademyId_ClassGroupId_EnrollmentId",
                table: "ChargeLine",
                columns: new[] { "AcademyId", "ClassGroupId", "EnrollmentId" });

            migrationBuilder.CreateIndex(
                name: "IX_ChargeLine_DraftSource",
                table: "ChargeLine",
                columns: new[] { "AcademyId", "MonthlyChargeId", "EnrollmentId", "ClassSessionId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_MonthlyCharge_AcademyId_StudentId",
                table: "MonthlyCharge",
                columns: new[] { "AcademyId", "StudentId" });

            migrationBuilder.CreateIndex(
                name: "IX_MonthlyCharge_AcademyId_Year_Month_StudentId",
                table: "MonthlyCharge",
                columns: new[] { "AcademyId", "Year", "Month", "StudentId" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ChargeLine");

            migrationBuilder.DropTable(
                name: "MonthlyCharge");
        }
    }
}
