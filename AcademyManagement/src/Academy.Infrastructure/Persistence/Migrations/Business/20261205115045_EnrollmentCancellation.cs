using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Academy.Infrastructure.Persistence.Migrations.Business
{
    /// <inheritdoc />
    public partial class EnrollmentCancellation : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Enrollment_AcademyId_StudentId_ClassGroupId_StartDate",
                table: "Enrollment");

            migrationBuilder.AddColumn<bool>(
                name: "IsCancelled",
                table: "Enrollment",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.CreateIndex(
                name: "IX_Enrollment_AcademyId_StudentId_ClassGroupId_StartDate",
                table: "Enrollment",
                columns: new[] { "AcademyId", "StudentId", "ClassGroupId", "StartDate" },
                unique: true,
                filter: "NOT \"IsCancelled\"");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Enrollment_AcademyId_StudentId_ClassGroupId_StartDate",
                table: "Enrollment");

            migrationBuilder.DropColumn(
                name: "IsCancelled",
                table: "Enrollment");

            migrationBuilder.CreateIndex(
                name: "IX_Enrollment_AcademyId_StudentId_ClassGroupId_StartDate",
                table: "Enrollment",
                columns: new[] { "AcademyId", "StudentId", "ClassGroupId", "StartDate" },
                unique: true);
        }
    }
}
