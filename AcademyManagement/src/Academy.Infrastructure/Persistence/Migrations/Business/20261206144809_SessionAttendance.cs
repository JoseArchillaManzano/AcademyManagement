using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Academy.Infrastructure.Persistence.Migrations.Business
{
    /// <inheritdoc />
    public partial class SessionAttendance : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddUniqueConstraint(
                name: "AK_SessionParticipant_AcademyId_Id",
                table: "SessionParticipant",
                columns: new[] { "AcademyId", "Id" });

            migrationBuilder.CreateTable(
                name: "AttendanceMark",
                columns: table => new
                {
                    AcademyId = table.Column<Guid>(type: "uuid", nullable: false),
                    ParticipantId = table.Column<Guid>(type: "uuid", nullable: false),
                    Revision = table.Column<int>(type: "integer", nullable: false),
                    Status = table.Column<int>(type: "integer", nullable: false),
                    RecordedBy = table.Column<string>(type: "text", nullable: false),
                    RecordedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AttendanceMark", x => new { x.AcademyId, x.ParticipantId, x.Revision });
                    table.CheckConstraint("CK_AttendanceMark_Revision", "\"Revision\" > 0");
                    table.CheckConstraint("CK_AttendanceMark_Status", "\"Status\" IN (0, 1, 2, 3)");
                    table.ForeignKey(
                        name: "FK_AttendanceMark_AspNetUsers_RecordedBy",
                        column: x => x.RecordedBy,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_AttendanceMark_SessionParticipant_AcademyId_ParticipantId",
                        columns: x => new { x.AcademyId, x.ParticipantId },
                        principalTable: "SessionParticipant",
                        principalColumns: new[] { "AcademyId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_AttendanceMark_RecordedBy",
                table: "AttendanceMark",
                column: "RecordedBy");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "AttendanceMark");

            migrationBuilder.DropUniqueConstraint(
                name: "AK_SessionParticipant_AcademyId_Id",
                table: "SessionParticipant");
        }
    }
}
