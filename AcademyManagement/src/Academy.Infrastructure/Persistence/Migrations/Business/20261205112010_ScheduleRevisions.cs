using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Academy.Infrastructure.Persistence.Migrations.Business
{
    /// <inheritdoc />
    public partial class ScheduleRevisions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "PreviousScheduleId",
                table: "ClassSchedule",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<uint>(
                name: "xmin",
                table: "ClassSchedule",
                type: "xid",
                rowVersion: true,
                nullable: false,
                defaultValue: 0u);

            migrationBuilder.CreateIndex(
                name: "IX_ClassSchedule_AcademyId_PreviousScheduleId",
                table: "ClassSchedule",
                columns: new[] { "AcademyId", "PreviousScheduleId" });

            migrationBuilder.AddForeignKey(
                name: "FK_ClassSchedule_ClassSchedule_AcademyId_PreviousScheduleId",
                table: "ClassSchedule",
                columns: new[] { "AcademyId", "PreviousScheduleId" },
                principalTable: "ClassSchedule",
                principalColumns: new[] { "AcademyId", "Id" },
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_ClassSchedule_ClassSchedule_AcademyId_PreviousScheduleId",
                table: "ClassSchedule");

            migrationBuilder.DropIndex(
                name: "IX_ClassSchedule_AcademyId_PreviousScheduleId",
                table: "ClassSchedule");

            migrationBuilder.DropColumn(
                name: "PreviousScheduleId",
                table: "ClassSchedule");

            migrationBuilder.DropColumn(
                name: "xmin",
                table: "ClassSchedule");
        }
    }
}
