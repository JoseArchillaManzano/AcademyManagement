using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Academy.Infrastructure.Persistence.Migrations.Business
{
    /// <inheritdoc />
    public partial class RecoveryBookings : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_SessionParticipant_AcademyId_ClassSessionId_StudentId",
                table: "SessionParticipant");

            migrationBuilder.AlterColumn<Guid>(
                name: "EnrollmentId",
                table: "SessionParticipant",
                type: "uuid",
                nullable: true,
                oldClrType: typeof(Guid),
                oldType: "uuid");

            migrationBuilder.AddColumn<bool>(
                name: "ReleasedForRecovery",
                table: "SessionParticipant",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AlterColumn<int>(
                name: "OriginRevision",
                table: "RecoveryCredit",
                type: "integer",
                nullable: true,
                oldClrType: typeof(int),
                oldType: "integer");

            migrationBuilder.AddColumn<bool>(
                name: "AdvanceNotice",
                table: "RecoveryCredit",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<int>(
                name: "Minutes",
                table: "RecoveryCredit",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.Sql("""
                UPDATE "RecoveryCredit" AS credit
                SET "Minutes" = (EXTRACT(EPOCH FROM (session."EndsAt" - session."StartsAt")) / 60)::integer
                FROM "SessionParticipant" AS participant
                JOIN "ClassSession" AS session
                  ON session."AcademyId" = participant."AcademyId" AND session."Id" = participant."ClassSessionId"
                WHERE participant."AcademyId" = credit."AcademyId"
                  AND participant."Id" = credit."OriginParticipantId"
                  AND session."EndsAt" > session."StartsAt"
                  AND MOD(EXTRACT(EPOCH FROM (session."EndsAt" - session."StartsAt")), 60) = 0;
                """);

            migrationBuilder.AddUniqueConstraint(
                name: "AK_RecoveryCredit_AcademyId_Id",
                table: "RecoveryCredit",
                columns: new[] { "AcademyId", "Id" });

            migrationBuilder.CreateTable(
                name: "RecoveryBooking",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    AcademyId = table.Column<Guid>(type: "uuid", nullable: false),
                    CreditId = table.Column<Guid>(type: "uuid", nullable: false),
                    TargetParticipantId = table.Column<Guid>(type: "uuid", nullable: false),
                    OperationId = table.Column<Guid>(type: "uuid", nullable: false),
                    BookedBy = table.Column<string>(type: "text", nullable: false),
                    BookedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    Minutes = table.Column<int>(type: "integer", nullable: false),
                    Status = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RecoveryBooking", x => x.Id);
                    table.CheckConstraint("CK_RecoveryBooking_Minutes", "\"Minutes\" > 0");
                    table.CheckConstraint("CK_RecoveryBooking_Status", "\"Status\" IN (0, 1, 2, 3, 4)");
                    table.ForeignKey(
                        name: "FK_RecoveryBooking_AspNetUsers_BookedBy",
                        column: x => x.BookedBy,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_RecoveryBooking_RecoveryCredit_AcademyId_CreditId",
                        columns: x => new { x.AcademyId, x.CreditId },
                        principalTable: "RecoveryCredit",
                        principalColumns: new[] { "AcademyId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_RecoveryBooking_SessionParticipant_AcademyId_TargetParticip~",
                        columns: x => new { x.AcademyId, x.TargetParticipantId },
                        principalTable: "SessionParticipant",
                        principalColumns: new[] { "AcademyId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "UX_SessionParticipant_Recovery",
                table: "SessionParticipant",
                columns: new[] { "AcademyId", "ClassSessionId", "StudentId" },
                unique: true,
                filter: "\"EnrollmentId\" IS NULL");

            migrationBuilder.CreateIndex(
                name: "UX_SessionParticipant_Regular",
                table: "SessionParticipant",
                columns: new[] { "AcademyId", "ClassSessionId", "StudentId" },
                unique: true,
                filter: "\"EnrollmentId\" IS NOT NULL");

            migrationBuilder.AddCheckConstraint(
                name: "CK_RecoveryCredit_Minutes",
                table: "RecoveryCredit",
                sql: "\"Minutes\" >= 0");

            migrationBuilder.CreateIndex(
                name: "IX_RecoveryBooking_AcademyId_CreditId",
                table: "RecoveryBooking",
                columns: new[] { "AcademyId", "CreditId" },
                unique: true,
                filter: "\"Status\" IN (0, 1, 3)");

            migrationBuilder.CreateIndex(
                name: "IX_RecoveryBooking_AcademyId_OperationId",
                table: "RecoveryBooking",
                columns: new[] { "AcademyId", "OperationId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_RecoveryBooking_AcademyId_TargetParticipantId",
                table: "RecoveryBooking",
                columns: new[] { "AcademyId", "TargetParticipantId" },
                unique: true,
                filter: "\"Status\" = 0");

            migrationBuilder.CreateIndex(
                name: "IX_RecoveryBooking_BookedBy",
                table: "RecoveryBooking",
                column: "BookedBy");

            migrationBuilder.AddForeignKey(
                name: "FK_RecoveryCredit_SessionParticipant_AcademyId_OriginParticipa~",
                table: "RecoveryCredit",
                columns: new[] { "AcademyId", "OriginParticipantId" },
                principalTable: "SessionParticipant",
                principalColumns: new[] { "AcademyId", "Id" },
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DO $$
                BEGIN
                    IF EXISTS (SELECT 1 FROM "RecoveryBooking")
                       OR EXISTS (SELECT 1 FROM "SessionParticipant" WHERE "EnrollmentId" IS NULL)
                       OR EXISTS (SELECT 1 FROM "RecoveryCredit" WHERE "AdvanceNotice") THEN
                        RAISE EXCEPTION 'Cannot remove recovery migrations after recording transfers or bookings';
                    END IF;
                END $$;
                """);
            migrationBuilder.DropForeignKey(
                name: "FK_RecoveryCredit_SessionParticipant_AcademyId_OriginParticipa~",
                table: "RecoveryCredit");

            migrationBuilder.DropTable(
                name: "RecoveryBooking");

            migrationBuilder.DropIndex(
                name: "UX_SessionParticipant_Recovery",
                table: "SessionParticipant");

            migrationBuilder.DropIndex(
                name: "UX_SessionParticipant_Regular",
                table: "SessionParticipant");

            migrationBuilder.DropUniqueConstraint(
                name: "AK_RecoveryCredit_AcademyId_Id",
                table: "RecoveryCredit");

            migrationBuilder.DropCheckConstraint(
                name: "CK_RecoveryCredit_Minutes",
                table: "RecoveryCredit");

            migrationBuilder.DropColumn(
                name: "ReleasedForRecovery",
                table: "SessionParticipant");

            migrationBuilder.DropColumn(
                name: "AdvanceNotice",
                table: "RecoveryCredit");

            migrationBuilder.DropColumn(
                name: "Minutes",
                table: "RecoveryCredit");

            migrationBuilder.AlterColumn<Guid>(
                name: "EnrollmentId",
                table: "SessionParticipant",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"),
                oldClrType: typeof(Guid),
                oldType: "uuid",
                oldNullable: true);

            migrationBuilder.AlterColumn<int>(
                name: "OriginRevision",
                table: "RecoveryCredit",
                type: "integer",
                nullable: false,
                defaultValue: 0,
                oldClrType: typeof(int),
                oldType: "integer",
                oldNullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_SessionParticipant_AcademyId_ClassSessionId_StudentId",
                table: "SessionParticipant",
                columns: new[] { "AcademyId", "ClassSessionId", "StudentId" },
                unique: true);
        }
    }
}
