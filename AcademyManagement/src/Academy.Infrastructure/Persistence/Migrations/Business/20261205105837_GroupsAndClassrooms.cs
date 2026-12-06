using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Academy.Infrastructure.Persistence.Migrations.Business
{
    /// <inheritdoc />
    public partial class GroupsAndClassrooms : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ClassGroup",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    AcademyId = table.Column<Guid>(type: "uuid", nullable: false),
                    TeachingServiceId = table.Column<Guid>(type: "uuid", nullable: false),
                    Name = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    IsActive = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ClassGroup", x => x.Id);
                    table.UniqueConstraint("AK_ClassGroup_AcademyId_Id", x => new { x.AcademyId, x.Id });
                    table.ForeignKey(
                        name: "FK_ClassGroup_TeachingService_AcademyId_TeachingServiceId",
                        columns: x => new { x.AcademyId, x.TeachingServiceId },
                        principalTable: "TeachingService",
                        principalColumns: new[] { "AcademyId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "Classroom",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    AcademyId = table.Column<Guid>(type: "uuid", nullable: false),
                    Name = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    Capacity = table.Column<int>(type: "integer", nullable: false),
                    IsActive = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Classroom", x => x.Id);
                    table.UniqueConstraint("AK_Classroom_AcademyId_Id", x => new { x.AcademyId, x.Id });
                    table.CheckConstraint("CK_Classroom_Capacity", "\"Capacity\" > 0");
                    table.ForeignKey(
                        name: "FK_Classroom_Organizations_AcademyId",
                        column: x => x.AcademyId,
                        principalTable: "Organizations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ClassGroupEducationLevel",
                columns: table => new
                {
                    AcademyId = table.Column<Guid>(type: "uuid", nullable: false),
                    ClassGroupId = table.Column<Guid>(type: "uuid", nullable: false),
                    EducationLevelId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ClassGroupEducationLevel", x => new { x.AcademyId, x.ClassGroupId, x.EducationLevelId });
                    table.ForeignKey(
                        name: "FK_ClassGroupEducationLevel_ClassGroup_AcademyId_ClassGroupId",
                        columns: x => new { x.AcademyId, x.ClassGroupId },
                        principalTable: "ClassGroup",
                        principalColumns: new[] { "AcademyId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ClassGroupEducationLevel_EducationLevel_AcademyId_Education~",
                        columns: x => new { x.AcademyId, x.EducationLevelId },
                        principalTable: "EducationLevel",
                        principalColumns: new[] { "AcademyId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ClassGroupSubject",
                columns: table => new
                {
                    AcademyId = table.Column<Guid>(type: "uuid", nullable: false),
                    ClassGroupId = table.Column<Guid>(type: "uuid", nullable: false),
                    SubjectId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ClassGroupSubject", x => new { x.AcademyId, x.ClassGroupId, x.SubjectId });
                    table.ForeignKey(
                        name: "FK_ClassGroupSubject_ClassGroup_AcademyId_ClassGroupId",
                        columns: x => new { x.AcademyId, x.ClassGroupId },
                        principalTable: "ClassGroup",
                        principalColumns: new[] { "AcademyId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ClassGroupSubject_Subject_AcademyId_SubjectId",
                        columns: x => new { x.AcademyId, x.SubjectId },
                        principalTable: "Subject",
                        principalColumns: new[] { "AcademyId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ClassGroup_AcademyId_TeachingServiceId_IsActive",
                table: "ClassGroup",
                columns: new[] { "AcademyId", "TeachingServiceId", "IsActive" });

            migrationBuilder.CreateIndex(
                name: "IX_ClassGroupEducationLevel_AcademyId_EducationLevelId",
                table: "ClassGroupEducationLevel",
                columns: new[] { "AcademyId", "EducationLevelId" });

            migrationBuilder.CreateIndex(
                name: "IX_ClassGroupSubject_AcademyId_SubjectId",
                table: "ClassGroupSubject",
                columns: new[] { "AcademyId", "SubjectId" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ClassGroupEducationLevel");

            migrationBuilder.DropTable(
                name: "ClassGroupSubject");

            migrationBuilder.DropTable(
                name: "Classroom");

            migrationBuilder.DropTable(
                name: "ClassGroup");
        }
    }
}
