using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Academy.Infrastructure.Persistence.Migrations.Business
{
    /// <inheritdoc />
    public partial class AcademicHistory : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "AcademicYear",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    AcademyId = table.Column<Guid>(type: "uuid", nullable: false),
                    Name = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    StartDate = table.Column<DateOnly>(type: "date", nullable: false),
                    EndDate = table.Column<DateOnly>(type: "date", nullable: false),
                    IsActive = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AcademicYear", x => x.Id);
                    table.UniqueConstraint("AK_AcademicYear_AcademyId_Id", x => new { x.AcademyId, x.Id });
                    table.CheckConstraint("CK_AcademicYear_Dates", "\"EndDate\" > \"StartDate\"");
                    table.ForeignKey(
                        name: "FK_AcademicYear_Organizations_AcademyId",
                        column: x => x.AcademyId,
                        principalTable: "Organizations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "EducationLevel",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    AcademyId = table.Column<Guid>(type: "uuid", nullable: false),
                    Name = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    Category = table.Column<int>(type: "integer", nullable: false),
                    SortOrder = table.Column<int>(type: "integer", nullable: false),
                    IsActive = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_EducationLevel", x => x.Id);
                    table.UniqueConstraint("AK_EducationLevel_AcademyId_Id", x => new { x.AcademyId, x.Id });
                    table.ForeignKey(
                        name: "FK_EducationLevel_Organizations_AcademyId",
                        column: x => x.AcademyId,
                        principalTable: "Organizations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "StudentAcademicRecord",
                columns: table => new
                {
                    AcademyId = table.Column<Guid>(type: "uuid", nullable: false),
                    StudentId = table.Column<Guid>(type: "uuid", nullable: false),
                    AcademicYearId = table.Column<Guid>(type: "uuid", nullable: false),
                    EducationLevelId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_StudentAcademicRecord", x => new { x.AcademyId, x.StudentId, x.AcademicYearId });
                    table.ForeignKey(
                        name: "FK_StudentAcademicRecord_AcademicYear_AcademyId_AcademicYearId",
                        columns: x => new { x.AcademyId, x.AcademicYearId },
                        principalTable: "AcademicYear",
                        principalColumns: new[] { "AcademyId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_StudentAcademicRecord_EducationLevel_AcademyId_EducationLev~",
                        columns: x => new { x.AcademyId, x.EducationLevelId },
                        principalTable: "EducationLevel",
                        principalColumns: new[] { "AcademyId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_StudentAcademicRecord_Student_AcademyId_StudentId",
                        columns: x => new { x.AcademyId, x.StudentId },
                        principalTable: "Student",
                        principalColumns: new[] { "AcademyId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_AcademicYear_AcademyId_Name",
                table: "AcademicYear",
                columns: new[] { "AcademyId", "Name" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_EducationLevel_AcademyId_Category_Name",
                table: "EducationLevel",
                columns: new[] { "AcademyId", "Category", "Name" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_StudentAcademicRecord_AcademyId_AcademicYearId",
                table: "StudentAcademicRecord",
                columns: new[] { "AcademyId", "AcademicYearId" });

            migrationBuilder.CreateIndex(
                name: "IX_StudentAcademicRecord_AcademyId_EducationLevelId",
                table: "StudentAcademicRecord",
                columns: new[] { "AcademyId", "EducationLevelId" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "StudentAcademicRecord");

            migrationBuilder.DropTable(
                name: "AcademicYear");

            migrationBuilder.DropTable(
                name: "EducationLevel");
        }
    }
}
