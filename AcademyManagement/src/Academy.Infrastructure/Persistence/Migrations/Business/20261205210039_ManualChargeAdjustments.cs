using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Academy.Infrastructure.Persistence.Migrations.Business
{
    /// <inheritdoc />
    public partial class ManualChargeAdjustments : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ChargeAdjustment",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    AcademyId = table.Column<Guid>(type: "uuid", nullable: false),
                    MonthlyChargeId = table.Column<Guid>(type: "uuid", nullable: false),
                    OperationId = table.Column<Guid>(type: "uuid", nullable: false),
                    Amount = table.Column<decimal>(type: "numeric(14,2)", precision: 14, scale: 2, nullable: false),
                    Reason = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    CreatedBy = table.Column<string>(type: "text", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ChargeAdjustment", x => x.Id);
                    table.CheckConstraint("CK_ChargeAdjustment_Amount", "\"Amount\" <> 0");
                    table.ForeignKey(
                        name: "FK_ChargeAdjustment_AspNetUsers_CreatedBy",
                        column: x => x.CreatedBy,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ChargeAdjustment_MonthlyCharge_AcademyId_MonthlyChargeId",
                        columns: x => new { x.AcademyId, x.MonthlyChargeId },
                        principalTable: "MonthlyCharge",
                        principalColumns: new[] { "AcademyId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ChargeAdjustment_AcademyId_MonthlyChargeId",
                table: "ChargeAdjustment",
                columns: new[] { "AcademyId", "MonthlyChargeId" });

            migrationBuilder.CreateIndex(
                name: "IX_ChargeAdjustment_AcademyId_OperationId",
                table: "ChargeAdjustment",
                columns: new[] { "AcademyId", "OperationId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ChargeAdjustment_CreatedBy",
                table: "ChargeAdjustment",
                column: "CreatedBy");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ChargeAdjustment");
        }
    }
}
