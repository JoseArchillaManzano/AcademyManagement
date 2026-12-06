using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Academy.Infrastructure.Persistence.Migrations.Business
{
    /// <inheritdoc />
    public partial class ExpenseCorrections : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "IsVoided",
                table: "Expense",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<int>(
                name: "Revision",
                table: "Expense",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.CreateTable(
                name: "ExpenseChange",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    AcademyId = table.Column<Guid>(type: "uuid", nullable: false),
                    ExpenseId = table.Column<Guid>(type: "uuid", nullable: false),
                    OperationId = table.Column<Guid>(type: "uuid", nullable: false),
                    Number = table.Column<int>(type: "integer", nullable: false),
                    Before = table.Column<string>(type: "jsonb", nullable: false),
                    After = table.Column<string>(type: "jsonb", nullable: true),
                    Reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    Actor = table.Column<string>(type: "text", nullable: false),
                    OccurredAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ExpenseChange", x => x.Id);
                    table.CheckConstraint("CK_ExpenseChange_Details", "\"Number\" > 0 AND length(btrim(\"Reason\")) > 0");
                    table.ForeignKey(
                        name: "FK_ExpenseChange_AspNetUsers_Actor",
                        column: x => x.Actor,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ExpenseChange_Expense_AcademyId_ExpenseId",
                        columns: x => new { x.AcademyId, x.ExpenseId },
                        principalTable: "Expense",
                        principalColumns: new[] { "AcademyId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ExpenseChange_AcademyId_ExpenseId_Number",
                table: "ExpenseChange",
                columns: new[] { "AcademyId", "ExpenseId", "Number" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ExpenseChange_AcademyId_OperationId",
                table: "ExpenseChange",
                columns: new[] { "AcademyId", "OperationId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ExpenseChange_Actor",
                table: "ExpenseChange",
                column: "Actor");

            migrationBuilder.Sql("""
                CREATE FUNCTION reject_expense_change_mutation() RETURNS trigger LANGUAGE plpgsql AS $$
                BEGIN
                    RAISE EXCEPTION 'Expense change history is immutable.';
                END;
                $$;

                CREATE TRIGGER "TR_ExpenseChange_Immutable"
                BEFORE UPDATE OR DELETE ON "ExpenseChange"
                FOR EACH ROW EXECUTE FUNCTION reject_expense_change_mutation();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DO $$
                BEGIN
                    IF EXISTS (SELECT 1 FROM "ExpenseChange") THEN
                        RAISE EXCEPTION 'Cannot remove recorded expense correction history.';
                    END IF;
                END;
                $$;
                """);

            migrationBuilder.DropTable(
                name: "ExpenseChange");
            migrationBuilder.Sql("DROP FUNCTION reject_expense_change_mutation();");

            migrationBuilder.DropColumn(
                name: "IsVoided",
                table: "Expense");

            migrationBuilder.DropColumn(
                name: "Revision",
                table: "Expense");
        }
    }
}
