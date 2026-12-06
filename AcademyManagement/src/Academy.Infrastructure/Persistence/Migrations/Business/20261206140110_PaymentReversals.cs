using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Academy.Infrastructure.Persistence.Migrations.Business
{
    /// <inheritdoc />
    public partial class PaymentReversals : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "PaymentReversal",
                columns: table => new
                {
                    AcademyId = table.Column<Guid>(type: "uuid", nullable: false),
                    PaymentId = table.Column<Guid>(type: "uuid", nullable: false),
                    StudentId = table.Column<Guid>(type: "uuid", nullable: false),
                    OperationId = table.Column<Guid>(type: "uuid", nullable: false),
                    Reason = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    ReversedBy = table.Column<string>(type: "text", nullable: false),
                    ReversedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ReversedOn = table.Column<DateOnly>(type: "date", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PaymentReversal", x => new { x.AcademyId, x.PaymentId });
                    table.CheckConstraint("CK_PaymentReversal_Reason", "length(btrim(\"Reason\")) > 0");
                    table.ForeignKey(
                        name: "FK_PaymentReversal_AspNetUsers_ReversedBy",
                        column: x => x.ReversedBy,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_PaymentReversal_Payment_AcademyId_StudentId_PaymentId",
                        columns: x => new { x.AcademyId, x.StudentId, x.PaymentId },
                        principalTable: "Payment",
                        principalColumns: new[] { "AcademyId", "StudentId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_PaymentReversal_AcademyId_OperationId",
                table: "PaymentReversal",
                columns: new[] { "AcademyId", "OperationId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PaymentReversal_AcademyId_StudentId_PaymentId",
                table: "PaymentReversal",
                columns: new[] { "AcademyId", "StudentId", "PaymentId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PaymentReversal_ReversedBy",
                table: "PaymentReversal",
                column: "ReversedBy");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "PaymentReversal");
        }
    }
}
