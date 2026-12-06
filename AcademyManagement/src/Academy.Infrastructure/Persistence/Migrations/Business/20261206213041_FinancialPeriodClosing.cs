using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Academy.Infrastructure.Persistence.Migrations.Business
{
    /// <inheritdoc />
    public partial class FinancialPeriodClosing : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "FinancialPeriod",
                columns: table => new
                {
                    AcademyId = table.Column<Guid>(type: "uuid", nullable: false),
                    Month = table.Column<DateOnly>(type: "date", nullable: false),
                    IsClosed = table.Column<bool>(type: "boolean", nullable: false),
                    Version = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_FinancialPeriod", x => new { x.AcademyId, x.Month });
                    table.CheckConstraint("CK_FinancialPeriod_Month", "EXTRACT(DAY FROM \"Month\") = 1");
                    table.ForeignKey(
                        name: "FK_FinancialPeriod_Organizations_AcademyId",
                        column: x => x.AcademyId,
                        principalTable: "Organizations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "FinancialPeriodEvent",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    AcademyId = table.Column<Guid>(type: "uuid", nullable: false),
                    Month = table.Column<DateOnly>(type: "date", nullable: false),
                    OperationId = table.Column<Guid>(type: "uuid", nullable: false),
                    ExpectedVersion = table.Column<Guid>(type: "uuid", nullable: true),
                    Closed = table.Column<bool>(type: "boolean", nullable: false),
                    ClosingNumber = table.Column<int>(type: "integer", nullable: false),
                    Reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    Actor = table.Column<string>(type: "text", nullable: false),
                    OccurredAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    Snapshot = table.Column<string>(type: "jsonb", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_FinancialPeriodEvent", x => x.Id);
                    table.CheckConstraint("CK_FinancialPeriodEvent_Details", "length(btrim(\"Reason\")) > 0 AND \"ClosingNumber\" > 0 AND (\"Closed\" = (\"Snapshot\" IS NOT NULL))");
                    table.ForeignKey(
                        name: "FK_FinancialPeriodEvent_AspNetUsers_Actor",
                        column: x => x.Actor,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_FinancialPeriodEvent_FinancialPeriod_AcademyId_Month",
                        columns: x => new { x.AcademyId, x.Month },
                        principalTable: "FinancialPeriod",
                        principalColumns: new[] { "AcademyId", "Month" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_FinancialPeriodEvent_AcademyId_Month_ClosingNumber_Closed",
                table: "FinancialPeriodEvent",
                columns: new[] { "AcademyId", "Month", "ClosingNumber", "Closed" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_FinancialPeriodEvent_AcademyId_OperationId",
                table: "FinancialPeriodEvent",
                columns: new[] { "AcademyId", "OperationId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_FinancialPeriodEvent_Actor",
                table: "FinancialPeriodEvent",
                column: "Actor");

            migrationBuilder.Sql("""
                CREATE FUNCTION reject_financial_period_event_changes() RETURNS trigger LANGUAGE plpgsql AS $$
                BEGIN
                    RAISE EXCEPTION 'Financial period history is immutable.';
                END;
                $$;

                CREATE TRIGGER "TR_FinancialPeriodEvent_Immutable"
                BEFORE UPDATE OR DELETE ON "FinancialPeriodEvent"
                FOR EACH ROW EXECUTE FUNCTION reject_financial_period_event_changes();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DO $$
                BEGIN
                    IF EXISTS (SELECT 1 FROM "FinancialPeriodEvent") THEN
                        RAISE EXCEPTION 'Cannot remove financial period closing with recorded history.';
                    END IF;
                END;
                $$;
                """);

            migrationBuilder.DropTable(
                name: "FinancialPeriodEvent");
            migrationBuilder.Sql("DROP FUNCTION reject_financial_period_event_changes();");

            migrationBuilder.DropTable(
                name: "FinancialPeriod");
        }
    }
}
