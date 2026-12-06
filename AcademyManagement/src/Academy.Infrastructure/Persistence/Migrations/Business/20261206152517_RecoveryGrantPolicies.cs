using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Academy.Infrastructure.Persistence.Migrations.Business
{
    /// <inheritdoc />
    public partial class RecoveryGrantPolicies : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "RecoveryPolicy",
                table: "Profiles",
                type: "integer",
                nullable: false,
                defaultValue: 1);

            migrationBuilder.CreateTable(
                name: "RecoveryCredit",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    AcademyId = table.Column<Guid>(type: "uuid", nullable: false),
                    OriginParticipantId = table.Column<Guid>(type: "uuid", nullable: false),
                    OriginRevision = table.Column<int>(type: "integer", nullable: false),
                    GrantedBy = table.Column<string>(type: "text", nullable: false),
                    GrantedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ManuallyGranted = table.Column<bool>(type: "boolean", nullable: false),
                    IsRevoked = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RecoveryCredit", x => x.Id);
                    table.ForeignKey(
                        name: "FK_RecoveryCredit_AspNetUsers_GrantedBy",
                        column: x => x.GrantedBy,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_RecoveryCredit_AttendanceMark_AcademyId_OriginParticipantId~",
                        columns: x => new { x.AcademyId, x.OriginParticipantId, x.OriginRevision },
                        principalTable: "AttendanceMark",
                        principalColumns: new[] { "AcademyId", "ParticipantId", "Revision" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.AddCheckConstraint(
                name: "CK_AcademyProfile_RecoveryPolicy",
                table: "Profiles",
                sql: "\"RecoveryPolicy\" IN (0, 1, 2)");

            migrationBuilder.CreateIndex(
                name: "IX_RecoveryCredit_AcademyId_OriginParticipantId",
                table: "RecoveryCredit",
                columns: new[] { "AcademyId", "OriginParticipantId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_RecoveryCredit_AcademyId_OriginParticipantId_OriginRevision",
                table: "RecoveryCredit",
                columns: new[] { "AcademyId", "OriginParticipantId", "OriginRevision" });

            migrationBuilder.CreateIndex(
                name: "IX_RecoveryCredit_GrantedBy",
                table: "RecoveryCredit",
                column: "GrantedBy");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "RecoveryCredit");

            migrationBuilder.DropCheckConstraint(
                name: "CK_AcademyProfile_RecoveryPolicy",
                table: "Profiles");

            migrationBuilder.DropColumn(
                name: "RecoveryPolicy",
                table: "Profiles");
        }
    }
}
