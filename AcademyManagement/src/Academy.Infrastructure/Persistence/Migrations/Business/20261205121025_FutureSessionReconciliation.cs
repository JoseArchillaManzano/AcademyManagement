using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Academy.Infrastructure.Persistence.Migrations.Business
{
    /// <inheritdoc />
    public partial class FutureSessionReconciliation : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_ClassSession_Status",
                table: "ClassSession");

            migrationBuilder.AddColumn<bool>(
                name: "IsActive",
                table: "SessionParticipant",
                type: "boolean",
                nullable: false,
                defaultValue: true);

            migrationBuilder.AddCheckConstraint(
                name: "CK_ClassSession_Status",
                table: "ClassSession",
                sql: "\"Status\" IN (0, 1, 2)");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_ClassSession_Status",
                table: "ClassSession");

            migrationBuilder.DropColumn(
                name: "IsActive",
                table: "SessionParticipant");

            migrationBuilder.AddCheckConstraint(
                name: "CK_ClassSession_Status",
                table: "ClassSession",
                sql: "\"Status\" IN (0, 1)");
        }
    }
}
