using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Academy.Infrastructure.Persistence.Migrations.Business
{
    /// <inheritdoc />
    public partial class TeacherSettlements : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "AllowTeacherOwnSettlement",
                table: "Profiles",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.CreateTable(
                name: "TeacherSessionPayDecision",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    AcademyId = table.Column<Guid>(type: "uuid", nullable: false),
                    ClassGroupId = table.Column<Guid>(type: "uuid", nullable: false),
                    ClassSessionId = table.Column<Guid>(type: "uuid", nullable: false),
                    Payable = table.Column<bool>(type: "boolean", nullable: false),
                    Reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    DecidedBy = table.Column<string>(type: "text", nullable: false),
                    DecidedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TeacherSessionPayDecision", x => x.Id);
                    table.CheckConstraint("CK_TeacherSessionPayDecision_Reason", "length(btrim(\"Reason\")) > 0");
                    table.ForeignKey(
                        name: "FK_TeacherSessionPayDecision_AspNetUsers_DecidedBy",
                        column: x => x.DecidedBy,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_TeacherSessionPayDecision_ClassSession_AcademyId_ClassGroup~",
                        columns: x => new { x.AcademyId, x.ClassGroupId, x.ClassSessionId },
                        principalTable: "ClassSession",
                        principalColumns: new[] { "AcademyId", "ClassGroupId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "TeacherSettlement",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    AcademyId = table.Column<Guid>(type: "uuid", nullable: false),
                    TeacherId = table.Column<Guid>(type: "uuid", nullable: false),
                    Year = table.Column<int>(type: "integer", nullable: false),
                    Month = table.Column<int>(type: "integer", nullable: false),
                    Version = table.Column<Guid>(type: "uuid", nullable: false),
                    Currency = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: false),
                    ApprovedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ApprovedBy = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TeacherSettlement", x => x.Id);
                    table.UniqueConstraint("AK_TeacherSettlement_AcademyId_Id", x => new { x.AcademyId, x.Id });
                    table.CheckConstraint("CK_TeacherSettlement_Period", "\"Year\" BETWEEN 1 AND 9999 AND \"Month\" BETWEEN 1 AND 12");
                    table.ForeignKey(
                        name: "FK_TeacherSettlement_AspNetUsers_ApprovedBy",
                        column: x => x.ApprovedBy,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_TeacherSettlement_Teacher_AcademyId_TeacherId",
                        columns: x => new { x.AcademyId, x.TeacherId },
                        principalTable: "Teacher",
                        principalColumns: new[] { "AcademyId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "TeacherPayment",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    AcademyId = table.Column<Guid>(type: "uuid", nullable: false),
                    SettlementId = table.Column<Guid>(type: "uuid", nullable: false),
                    OperationId = table.Column<Guid>(type: "uuid", nullable: false),
                    PaymentDate = table.Column<DateOnly>(type: "date", nullable: false),
                    Amount = table.Column<decimal>(type: "numeric(14,2)", precision: 14, scale: 2, nullable: false),
                    Method = table.Column<int>(type: "integer", nullable: false),
                    Status = table.Column<int>(type: "integer", nullable: false),
                    RecordedBy = table.Column<string>(type: "text", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TeacherPayment", x => x.Id);
                    table.UniqueConstraint("AK_TeacherPayment_AcademyId_Id", x => new { x.AcademyId, x.Id });
                    table.CheckConstraint("CK_TeacherPayment_Details", "\"Amount\" > 0 AND \"Status\" IN (0, 1) AND \"Method\" IN (0, 1, 2)");
                    table.ForeignKey(
                        name: "FK_TeacherPayment_AspNetUsers_RecordedBy",
                        column: x => x.RecordedBy,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_TeacherPayment_TeacherSettlement_AcademyId_SettlementId",
                        columns: x => new { x.AcademyId, x.SettlementId },
                        principalTable: "TeacherSettlement",
                        principalColumns: new[] { "AcademyId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "TeacherSettlementAdjustment",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    AcademyId = table.Column<Guid>(type: "uuid", nullable: false),
                    SettlementId = table.Column<Guid>(type: "uuid", nullable: false),
                    OperationId = table.Column<Guid>(type: "uuid", nullable: false),
                    Amount = table.Column<decimal>(type: "numeric(14,2)", precision: 14, scale: 2, nullable: false),
                    Reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    Actor = table.Column<string>(type: "text", nullable: false),
                    OccurredAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TeacherSettlementAdjustment", x => x.Id);
                    table.CheckConstraint("CK_TeacherSettlementAdjustment_Details", "\"Amount\" <> 0 AND length(btrim(\"Reason\")) > 0");
                    table.ForeignKey(
                        name: "FK_TeacherSettlementAdjustment_AspNetUsers_Actor",
                        column: x => x.Actor,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_TeacherSettlementAdjustment_TeacherSettlement_AcademyId_Set~",
                        columns: x => new { x.AcademyId, x.SettlementId },
                        principalTable: "TeacherSettlement",
                        principalColumns: new[] { "AcademyId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "TeacherSettlementEvent",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    AcademyId = table.Column<Guid>(type: "uuid", nullable: false),
                    SettlementId = table.Column<Guid>(type: "uuid", nullable: false),
                    OperationId = table.Column<Guid>(type: "uuid", nullable: false),
                    ExpectedVersion = table.Column<Guid>(type: "uuid", nullable: false),
                    Approved = table.Column<bool>(type: "boolean", nullable: false),
                    Snapshot = table.Column<string>(type: "jsonb", nullable: true),
                    Reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    Actor = table.Column<string>(type: "text", nullable: false),
                    OccurredAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TeacherSettlementEvent", x => x.Id);
                    table.CheckConstraint("CK_TeacherSettlementEvent_Details", "(\"Approved\" AND \"Snapshot\" IS NOT NULL AND \"Reason\" IS NULL) OR (NOT \"Approved\" AND \"Snapshot\" IS NULL AND \"Reason\" IS NOT NULL AND length(btrim(\"Reason\")) > 0)");
                    table.ForeignKey(
                        name: "FK_TeacherSettlementEvent_AspNetUsers_Actor",
                        column: x => x.Actor,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_TeacherSettlementEvent_TeacherSettlement_AcademyId_Settleme~",
                        columns: x => new { x.AcademyId, x.SettlementId },
                        principalTable: "TeacherSettlement",
                        principalColumns: new[] { "AcademyId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "TeacherSettlementLine",
                columns: table => new
                {
                    AcademyId = table.Column<Guid>(type: "uuid", nullable: false),
                    SettlementId = table.Column<Guid>(type: "uuid", nullable: false),
                    ClassSessionId = table.Column<Guid>(type: "uuid", nullable: false),
                    ClassGroupId = table.Column<Guid>(type: "uuid", nullable: false),
                    SessionDate = table.Column<DateOnly>(type: "date", nullable: false),
                    GroupName = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    Minutes = table.Column<int>(type: "integer", nullable: false),
                    Payable = table.Column<bool>(type: "boolean", nullable: true),
                    SessionStatus = table.Column<int>(type: "integer", nullable: false),
                    HourlyRate = table.Column<decimal>(type: "numeric(12,4)", precision: 12, scale: 4, nullable: true),
                    Amount = table.Column<decimal>(type: "numeric(14,2)", precision: 14, scale: 2, nullable: true),
                    Issue = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TeacherSettlementLine", x => new { x.AcademyId, x.SettlementId, x.ClassSessionId });
                    table.CheckConstraint("CK_TeacherSettlementLine_Values", "\"Minutes\" >= 0 AND (\"HourlyRate\" IS NULL OR \"HourlyRate\" >= 0)");
                    table.ForeignKey(
                        name: "FK_TeacherSettlementLine_ClassSession_AcademyId_ClassGroupId_C~",
                        columns: x => new { x.AcademyId, x.ClassGroupId, x.ClassSessionId },
                        principalTable: "ClassSession",
                        principalColumns: new[] { "AcademyId", "ClassGroupId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_TeacherSettlementLine_TeacherSettlement_AcademyId_Settlemen~",
                        columns: x => new { x.AcademyId, x.SettlementId },
                        principalTable: "TeacherSettlement",
                        principalColumns: new[] { "AcademyId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "TeacherPaymentReversal",
                columns: table => new
                {
                    AcademyId = table.Column<Guid>(type: "uuid", nullable: false),
                    PaymentId = table.Column<Guid>(type: "uuid", nullable: false),
                    OperationId = table.Column<Guid>(type: "uuid", nullable: false),
                    ReversedBy = table.Column<string>(type: "text", nullable: false),
                    Reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    ReversedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TeacherPaymentReversal", x => new { x.AcademyId, x.PaymentId });
                    table.CheckConstraint("CK_TeacherPaymentReversal_Reason", "length(btrim(\"Reason\")) > 0");
                    table.ForeignKey(
                        name: "FK_TeacherPaymentReversal_AspNetUsers_ReversedBy",
                        column: x => x.ReversedBy,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_TeacherPaymentReversal_TeacherPayment_AcademyId_PaymentId",
                        columns: x => new { x.AcademyId, x.PaymentId },
                        principalTable: "TeacherPayment",
                        principalColumns: new[] { "AcademyId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_TeacherPayment_AcademyId_OperationId",
                table: "TeacherPayment",
                columns: new[] { "AcademyId", "OperationId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_TeacherPayment_AcademyId_SettlementId",
                table: "TeacherPayment",
                columns: new[] { "AcademyId", "SettlementId" },
                unique: true,
                filter: "\"Status\" = 0");

            migrationBuilder.CreateIndex(
                name: "IX_TeacherPayment_RecordedBy",
                table: "TeacherPayment",
                column: "RecordedBy");

            migrationBuilder.CreateIndex(
                name: "IX_TeacherPaymentReversal_AcademyId_OperationId",
                table: "TeacherPaymentReversal",
                columns: new[] { "AcademyId", "OperationId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_TeacherPaymentReversal_ReversedBy",
                table: "TeacherPaymentReversal",
                column: "ReversedBy");

            migrationBuilder.CreateIndex(
                name: "IX_TeacherSessionPayDecision_AcademyId_ClassGroupId_ClassSessi~",
                table: "TeacherSessionPayDecision",
                columns: new[] { "AcademyId", "ClassGroupId", "ClassSessionId" });

            migrationBuilder.CreateIndex(
                name: "IX_TeacherSessionPayDecision_AcademyId_ClassSessionId_DecidedAt",
                table: "TeacherSessionPayDecision",
                columns: new[] { "AcademyId", "ClassSessionId", "DecidedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_TeacherSessionPayDecision_DecidedBy",
                table: "TeacherSessionPayDecision",
                column: "DecidedBy");

            migrationBuilder.CreateIndex(
                name: "IX_TeacherSettlement_AcademyId_TeacherId_Year_Month",
                table: "TeacherSettlement",
                columns: new[] { "AcademyId", "TeacherId", "Year", "Month" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_TeacherSettlement_ApprovedBy",
                table: "TeacherSettlement",
                column: "ApprovedBy");

            migrationBuilder.CreateIndex(
                name: "IX_TeacherSettlementAdjustment_AcademyId_OperationId",
                table: "TeacherSettlementAdjustment",
                columns: new[] { "AcademyId", "OperationId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_TeacherSettlementAdjustment_AcademyId_SettlementId",
                table: "TeacherSettlementAdjustment",
                columns: new[] { "AcademyId", "SettlementId" });

            migrationBuilder.CreateIndex(
                name: "IX_TeacherSettlementAdjustment_Actor",
                table: "TeacherSettlementAdjustment",
                column: "Actor");

            migrationBuilder.CreateIndex(
                name: "IX_TeacherSettlementEvent_AcademyId_OperationId",
                table: "TeacherSettlementEvent",
                columns: new[] { "AcademyId", "OperationId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_TeacherSettlementEvent_AcademyId_SettlementId",
                table: "TeacherSettlementEvent",
                columns: new[] { "AcademyId", "SettlementId" });

            migrationBuilder.CreateIndex(
                name: "IX_TeacherSettlementEvent_Actor",
                table: "TeacherSettlementEvent",
                column: "Actor");

            migrationBuilder.CreateIndex(
                name: "IX_TeacherSettlementLine_AcademyId_ClassGroupId_ClassSessionId",
                table: "TeacherSettlementLine",
                columns: new[] { "AcademyId", "ClassGroupId", "ClassSessionId" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DO $$
                BEGIN
                    IF EXISTS (SELECT 1 FROM "TeacherSettlementEvent")
                       OR EXISTS (SELECT 1 FROM "TeacherSettlementAdjustment")
                       OR EXISTS (SELECT 1 FROM "TeacherSessionPayDecision")
                       OR EXISTS (SELECT 1 FROM "TeacherPayment") THEN
                        RAISE EXCEPTION 'Cannot remove the teacher settlement schema while it contains financial history';
                    END IF;
                END $$;
                """);
            migrationBuilder.DropTable(
                name: "TeacherPaymentReversal");

            migrationBuilder.DropTable(
                name: "TeacherSessionPayDecision");

            migrationBuilder.DropTable(
                name: "TeacherSettlementAdjustment");

            migrationBuilder.DropTable(
                name: "TeacherSettlementEvent");

            migrationBuilder.DropTable(
                name: "TeacherSettlementLine");

            migrationBuilder.DropTable(
                name: "TeacherPayment");

            migrationBuilder.DropTable(
                name: "TeacherSettlement");

            migrationBuilder.DropColumn(
                name: "AllowTeacherOwnSettlement",
                table: "Profiles");
        }
    }
}
