using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Academy.Infrastructure.Persistence.Migrations.Business
{
    /// <inheritdoc />
    public partial class ClassCancellationCompensations : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_ChargeAdjustment_AcademyId_MonthlyChargeId",
                table: "ChargeAdjustment");

            migrationBuilder.AddUniqueConstraint(
                name: "AK_ChargeLine_AcademyId_MonthlyChargeId_Id",
                table: "ChargeLine",
                columns: new[] { "AcademyId", "MonthlyChargeId", "Id" });

            migrationBuilder.AddUniqueConstraint(
                name: "AK_ChargeAdjustment_AcademyId_MonthlyChargeId_Id",
                table: "ChargeAdjustment",
                columns: new[] { "AcademyId", "MonthlyChargeId", "Id" });

            migrationBuilder.CreateTable(
                name: "ClassCancellationEvent",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    AcademyId = table.Column<Guid>(type: "uuid", nullable: false),
                    SessionId = table.Column<Guid>(type: "uuid", nullable: false),
                    GroupId = table.Column<Guid>(type: "uuid", nullable: false),
                    Date = table.Column<DateOnly>(type: "date", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    CreatedBy = table.Column<string>(type: "text", nullable: false),
                    Reason = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    RestoredAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    RestoredOn = table.Column<DateOnly>(type: "date", nullable: true),
                    RestoredBy = table.Column<string>(type: "text", nullable: true),
                    RestorationReason = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ClassCancellationEvent", x => x.Id);
                    table.UniqueConstraint("AK_ClassCancellationEvent_AcademyId_Id", x => new { x.AcademyId, x.Id });
                    table.ForeignKey(
                        name: "FK_ClassCancellationEvent_ClassSession_AcademyId_GroupId_Sessi~",
                        columns: x => new { x.AcademyId, x.GroupId, x.SessionId },
                        principalTable: "ClassSession",
                        principalColumns: new[] { "AcademyId", "ClassGroupId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "CancellationCorrection",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    AcademyId = table.Column<Guid>(type: "uuid", nullable: false),
                    CancellationId = table.Column<Guid>(type: "uuid", nullable: false),
                    LineId = table.Column<Guid>(type: "uuid", nullable: false),
                    SourceChargeId = table.Column<Guid>(type: "uuid", nullable: false),
                    StudentId = table.Column<Guid>(type: "uuid", nullable: false),
                    Amount = table.Column<decimal>(type: "numeric(14,2)", precision: 14, scale: 2, nullable: false),
                    Kind = table.Column<int>(type: "integer", nullable: false),
                    LinkedAdjustmentId = table.Column<Guid>(type: "uuid", nullable: true),
                    ReviewedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ReviewedBy = table.Column<string>(type: "text", nullable: true),
                    ReviewReason = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CancellationCorrection", x => x.Id);
                    table.UniqueConstraint("AK_CancellationCorrection_AcademyId_StudentId_Id", x => new { x.AcademyId, x.StudentId, x.Id });
                    table.ForeignKey(
                        name: "FK_CancellationCorrection_ChargeAdjustment_AcademyId_SourceCha~",
                        columns: x => new { x.AcademyId, x.SourceChargeId, x.LinkedAdjustmentId },
                        principalTable: "ChargeAdjustment",
                        principalColumns: new[] { "AcademyId", "MonthlyChargeId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_CancellationCorrection_ChargeLine_AcademyId_SourceChargeId_~",
                        columns: x => new { x.AcademyId, x.SourceChargeId, x.LineId },
                        principalTable: "ChargeLine",
                        principalColumns: new[] { "AcademyId", "MonthlyChargeId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_CancellationCorrection_ClassCancellationEvent_AcademyId_Can~",
                        columns: x => new { x.AcademyId, x.CancellationId },
                        principalTable: "ClassCancellationEvent",
                        principalColumns: new[] { "AcademyId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_CancellationCorrection_MonthlyCharge_AcademyId_StudentId_So~",
                        columns: x => new { x.AcademyId, x.StudentId, x.SourceChargeId },
                        principalTable: "MonthlyCharge",
                        principalColumns: new[] { "AcademyId", "StudentId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "CompensationApplication",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    AcademyId = table.Column<Guid>(type: "uuid", nullable: false),
                    CorrectionId = table.Column<Guid>(type: "uuid", nullable: false),
                    StudentId = table.Column<Guid>(type: "uuid", nullable: false),
                    ChargeId = table.Column<Guid>(type: "uuid", nullable: false),
                    Amount = table.Column<decimal>(type: "numeric(14,2)", precision: 14, scale: 2, nullable: false),
                    Date = table.Column<DateOnly>(type: "date", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    CreatedBy = table.Column<string>(type: "text", nullable: false),
                    ReversalId = table.Column<Guid>(type: "uuid", nullable: true),
                    ReversedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ReversedBy = table.Column<string>(type: "text", nullable: true),
                    ReversalReason = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CompensationApplication", x => x.Id);
                    table.ForeignKey(
                        name: "FK_CompensationApplication_CancellationCorrection_AcademyId_St~",
                        columns: x => new { x.AcademyId, x.StudentId, x.CorrectionId },
                        principalTable: "CancellationCorrection",
                        principalColumns: new[] { "AcademyId", "StudentId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_CompensationApplication_MonthlyCharge_AcademyId_StudentId_C~",
                        columns: x => new { x.AcademyId, x.StudentId, x.ChargeId },
                        principalTable: "MonthlyCharge",
                        principalColumns: new[] { "AcademyId", "StudentId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_CancellationCorrection_AcademyId_CancellationId_LineId",
                table: "CancellationCorrection",
                columns: new[] { "AcademyId", "CancellationId", "LineId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_CancellationCorrection_AcademyId_LinkedAdjustmentId",
                table: "CancellationCorrection",
                columns: new[] { "AcademyId", "LinkedAdjustmentId" },
                unique: true,
                filter: "\"LinkedAdjustmentId\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_CancellationCorrection_AcademyId_SourceChargeId_LineId",
                table: "CancellationCorrection",
                columns: new[] { "AcademyId", "SourceChargeId", "LineId" });

            migrationBuilder.CreateIndex(
                name: "IX_CancellationCorrection_AcademyId_SourceChargeId_LinkedAdjus~",
                table: "CancellationCorrection",
                columns: new[] { "AcademyId", "SourceChargeId", "LinkedAdjustmentId" });

            migrationBuilder.CreateIndex(
                name: "IX_CancellationCorrection_AcademyId_StudentId_SourceChargeId",
                table: "CancellationCorrection",
                columns: new[] { "AcademyId", "StudentId", "SourceChargeId" });

            migrationBuilder.CreateIndex(
                name: "IX_ClassCancellationEvent_AcademyId_GroupId_SessionId",
                table: "ClassCancellationEvent",
                columns: new[] { "AcademyId", "GroupId", "SessionId" });

            migrationBuilder.CreateIndex(
                name: "IX_ClassCancellationEvent_AcademyId_SessionId",
                table: "ClassCancellationEvent",
                columns: new[] { "AcademyId", "SessionId" },
                unique: true,
                filter: "\"RestoredAt\" IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_CompensationApplication_AcademyId_CorrectionId",
                table: "CompensationApplication",
                columns: new[] { "AcademyId", "CorrectionId" },
                unique: true,
                filter: "\"ReversedAt\" IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_CompensationApplication_AcademyId_ReversalId",
                table: "CompensationApplication",
                columns: new[] { "AcademyId", "ReversalId" },
                unique: true,
                filter: "\"ReversalId\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_CompensationApplication_AcademyId_StudentId_ChargeId",
                table: "CompensationApplication",
                columns: new[] { "AcademyId", "StudentId", "ChargeId" });

            migrationBuilder.CreateIndex(
                name: "IX_CompensationApplication_AcademyId_StudentId_CorrectionId",
                table: "CompensationApplication",
                columns: new[] { "AcademyId", "StudentId", "CorrectionId" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "CompensationApplication");

            migrationBuilder.DropTable(
                name: "CancellationCorrection");

            migrationBuilder.DropTable(
                name: "ClassCancellationEvent");

            migrationBuilder.DropUniqueConstraint(
                name: "AK_ChargeLine_AcademyId_MonthlyChargeId_Id",
                table: "ChargeLine");

            migrationBuilder.DropUniqueConstraint(
                name: "AK_ChargeAdjustment_AcademyId_MonthlyChargeId_Id",
                table: "ChargeAdjustment");

            migrationBuilder.CreateIndex(
                name: "IX_ChargeAdjustment_AcademyId_MonthlyChargeId",
                table: "ChargeAdjustment",
                columns: new[] { "AcademyId", "MonthlyChargeId" });
        }
    }
}
