using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Academy.Infrastructure.Persistence.Migrations.Business
{
    /// <inheritdoc />
    public partial class ManualFullPayments : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_MonthlyCharge_AcademyId_StudentId",
                table: "MonthlyCharge");

            migrationBuilder.AddUniqueConstraint(
                name: "AK_MonthlyCharge_AcademyId_StudentId_Id",
                table: "MonthlyCharge",
                columns: new[] { "AcademyId", "StudentId", "Id" });

            migrationBuilder.CreateTable(
                name: "Payment",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    AcademyId = table.Column<Guid>(type: "uuid", nullable: false),
                    StudentId = table.Column<Guid>(type: "uuid", nullable: false),
                    OperationId = table.Column<Guid>(type: "uuid", nullable: false),
                    PaymentDate = table.Column<DateOnly>(type: "date", nullable: false),
                    Amount = table.Column<decimal>(type: "numeric(14,2)", precision: 14, scale: 2, nullable: false),
                    Method = table.Column<int>(type: "integer", nullable: false),
                    Status = table.Column<int>(type: "integer", nullable: false),
                    RecordedBy = table.Column<string>(type: "text", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Payment", x => x.Id);
                    table.UniqueConstraint("AK_Payment_AcademyId_StudentId_Id", x => new { x.AcademyId, x.StudentId, x.Id });
                    table.CheckConstraint("CK_Payment_Amount", "\"Amount\" > 0");
                    table.CheckConstraint("CK_Payment_Method", "\"Method\" IN (0, 1, 2)");
                    table.CheckConstraint("CK_Payment_Status", "\"Status\" IN (0, 1)");
                    table.ForeignKey(
                        name: "FK_Payment_AspNetUsers_RecordedBy",
                        column: x => x.RecordedBy,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Payment_Student_AcademyId_StudentId",
                        columns: x => new { x.AcademyId, x.StudentId },
                        principalTable: "Student",
                        principalColumns: new[] { "AcademyId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "PaymentAllocation",
                columns: table => new
                {
                    AcademyId = table.Column<Guid>(type: "uuid", nullable: false),
                    PaymentId = table.Column<Guid>(type: "uuid", nullable: false),
                    MonthlyChargeId = table.Column<Guid>(type: "uuid", nullable: false),
                    StudentId = table.Column<Guid>(type: "uuid", nullable: false),
                    Amount = table.Column<decimal>(type: "numeric(14,2)", precision: 14, scale: 2, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PaymentAllocation", x => new { x.AcademyId, x.PaymentId, x.MonthlyChargeId });
                    table.CheckConstraint("CK_PaymentAllocation_Amount", "\"Amount\" > 0");
                    table.ForeignKey(
                        name: "FK_PaymentAllocation_MonthlyCharge_AcademyId_StudentId_Monthly~",
                        columns: x => new { x.AcademyId, x.StudentId, x.MonthlyChargeId },
                        principalTable: "MonthlyCharge",
                        principalColumns: new[] { "AcademyId", "StudentId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_PaymentAllocation_Payment_AcademyId_StudentId_PaymentId",
                        columns: x => new { x.AcademyId, x.StudentId, x.PaymentId },
                        principalTable: "Payment",
                        principalColumns: new[] { "AcademyId", "StudentId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Payment_AcademyId_OperationId",
                table: "Payment",
                columns: new[] { "AcademyId", "OperationId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Payment_AcademyId_PaymentDate",
                table: "Payment",
                columns: new[] { "AcademyId", "PaymentDate" });

            migrationBuilder.CreateIndex(
                name: "IX_Payment_RecordedBy",
                table: "Payment",
                column: "RecordedBy");

            migrationBuilder.CreateIndex(
                name: "IX_PaymentAllocation_AcademyId_StudentId_MonthlyChargeId",
                table: "PaymentAllocation",
                columns: new[] { "AcademyId", "StudentId", "MonthlyChargeId" });

            migrationBuilder.CreateIndex(
                name: "IX_PaymentAllocation_AcademyId_StudentId_PaymentId",
                table: "PaymentAllocation",
                columns: new[] { "AcademyId", "StudentId", "PaymentId" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "PaymentAllocation");

            migrationBuilder.DropTable(
                name: "Payment");

            migrationBuilder.DropUniqueConstraint(
                name: "AK_MonthlyCharge_AcademyId_StudentId_Id",
                table: "MonthlyCharge");

            migrationBuilder.CreateIndex(
                name: "IX_MonthlyCharge_AcademyId_StudentId",
                table: "MonthlyCharge",
                columns: new[] { "AcademyId", "StudentId" });
        }
    }
}
