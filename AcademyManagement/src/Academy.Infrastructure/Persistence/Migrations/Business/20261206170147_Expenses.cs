using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Academy.Infrastructure.Persistence.Migrations.Business
{
    /// <inheritdoc />
    public partial class Expenses : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ExpenseCategory",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    AcademyId = table.Column<Guid>(type: "uuid", nullable: false),
                    Name = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    NormalizedName = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    IsActive = table.Column<bool>(type: "boolean", nullable: false),
                    Version = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ExpenseCategory", x => x.Id);
                    table.UniqueConstraint("AK_ExpenseCategory_AcademyId_Id", x => new { x.AcademyId, x.Id });
                    table.ForeignKey(
                        name: "FK_ExpenseCategory_Organizations_AcademyId",
                        column: x => x.AcademyId,
                        principalTable: "Organizations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "RecurringExpense",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    AcademyId = table.Column<Guid>(type: "uuid", nullable: false),
                    CreationOperationId = table.Column<Guid>(type: "uuid", nullable: false),
                    Version = table.Column<Guid>(type: "uuid", nullable: false),
                    EndsOn = table.Column<DateOnly>(type: "date", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RecurringExpense", x => x.Id);
                    table.UniqueConstraint("AK_RecurringExpense_AcademyId_Id", x => new { x.AcademyId, x.Id });
                    table.ForeignKey(
                        name: "FK_RecurringExpense_Organizations_AcademyId",
                        column: x => x.AcademyId,
                        principalTable: "Organizations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "RecurringExpenseVersion",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    AcademyId = table.Column<Guid>(type: "uuid", nullable: false),
                    RuleId = table.Column<Guid>(type: "uuid", nullable: false),
                    OperationId = table.Column<Guid>(type: "uuid", nullable: false),
                    Revision = table.Column<int>(type: "integer", nullable: false),
                    EffectiveFrom = table.Column<DateOnly>(type: "date", nullable: false),
                    DayOfMonth = table.Column<int>(type: "integer", nullable: false),
                    CategoryId = table.Column<Guid>(type: "uuid", nullable: false),
                    CategoryName = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    Description = table.Column<string>(type: "character varying(240)", maxLength: 240, nullable: false),
                    Currency = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: false),
                    Amount = table.Column<decimal>(type: "numeric(14,2)", precision: 14, scale: 2, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RecurringExpenseVersion", x => x.Id);
                    table.UniqueConstraint("AK_RecurringExpenseVersion_AcademyId_RuleId_Id", x => new { x.AcademyId, x.RuleId, x.Id });
                    table.CheckConstraint("CK_RecurringExpenseVersion_Details", "\"DayOfMonth\" BETWEEN 1 AND 31 AND \"Amount\" > 0 AND \"Revision\" >= 1");
                    table.ForeignKey(
                        name: "FK_RecurringExpenseVersion_ExpenseCategory_AcademyId_CategoryId",
                        columns: x => new { x.AcademyId, x.CategoryId },
                        principalTable: "ExpenseCategory",
                        principalColumns: new[] { "AcademyId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_RecurringExpenseVersion_RecurringExpense_AcademyId_RuleId",
                        columns: x => new { x.AcademyId, x.RuleId },
                        principalTable: "RecurringExpense",
                        principalColumns: new[] { "AcademyId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "Expense",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    AcademyId = table.Column<Guid>(type: "uuid", nullable: false),
                    CategoryId = table.Column<Guid>(type: "uuid", nullable: false),
                    CategoryName = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    Description = table.Column<string>(type: "character varying(240)", maxLength: 240, nullable: false),
                    Currency = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: false),
                    Amount = table.Column<decimal>(type: "numeric(14,2)", precision: 14, scale: 2, nullable: false),
                    AccrualDate = table.Column<DateOnly>(type: "date", nullable: false),
                    OperationId = table.Column<Guid>(type: "uuid", nullable: true),
                    RecurringExpenseId = table.Column<Guid>(type: "uuid", nullable: true),
                    RecurringExpenseVersionId = table.Column<Guid>(type: "uuid", nullable: true),
                    OccurrenceMonth = table.Column<DateOnly>(type: "date", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Expense", x => x.Id);
                    table.UniqueConstraint("AK_Expense_AcademyId_Id", x => new { x.AcademyId, x.Id });
                    table.CheckConstraint("CK_Expense_Amount", "\"Amount\" > 0");
                    table.CheckConstraint("CK_Expense_Origin", "(\"OperationId\" IS NOT NULL AND \"RecurringExpenseId\" IS NULL AND \"RecurringExpenseVersionId\" IS NULL AND \"OccurrenceMonth\" IS NULL) OR\n(\"OperationId\" IS NULL AND \"RecurringExpenseId\" IS NOT NULL AND \"RecurringExpenseVersionId\" IS NOT NULL AND\n \"OccurrenceMonth\" IS NOT NULL AND EXTRACT(DAY FROM \"OccurrenceMonth\") = 1 AND\n \"OccurrenceMonth\" = CAST(date_trunc('month', CAST(\"AccrualDate\" AS timestamp)) AS date))");
                    table.ForeignKey(
                        name: "FK_Expense_ExpenseCategory_AcademyId_CategoryId",
                        columns: x => new { x.AcademyId, x.CategoryId },
                        principalTable: "ExpenseCategory",
                        principalColumns: new[] { "AcademyId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Expense_RecurringExpenseVersion_AcademyId_RecurringExpenseI~",
                        columns: x => new { x.AcademyId, x.RecurringExpenseId, x.RecurringExpenseVersionId },
                        principalTable: "RecurringExpenseVersion",
                        principalColumns: new[] { "AcademyId", "RuleId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ExpensePayment",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    AcademyId = table.Column<Guid>(type: "uuid", nullable: false),
                    ExpenseId = table.Column<Guid>(type: "uuid", nullable: false),
                    OperationId = table.Column<Guid>(type: "uuid", nullable: false),
                    PaymentDate = table.Column<DateOnly>(type: "date", nullable: false),
                    Amount = table.Column<decimal>(type: "numeric(14,2)", precision: 14, scale: 2, nullable: false),
                    RecordedBy = table.Column<string>(type: "text", nullable: false),
                    Method = table.Column<int>(type: "integer", nullable: false),
                    Status = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ExpensePayment", x => x.Id);
                    table.UniqueConstraint("AK_ExpensePayment_AcademyId_Id", x => new { x.AcademyId, x.Id });
                    table.CheckConstraint("CK_ExpensePayment_Details", "\"Amount\" > 0 AND \"Status\" IN (0, 1) AND \"Method\" IN (0, 1, 2)");
                    table.ForeignKey(
                        name: "FK_ExpensePayment_AspNetUsers_RecordedBy",
                        column: x => x.RecordedBy,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ExpensePayment_Expense_AcademyId_ExpenseId",
                        columns: x => new { x.AcademyId, x.ExpenseId },
                        principalTable: "Expense",
                        principalColumns: new[] { "AcademyId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ExpensePaymentReversal",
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
                    table.PrimaryKey("PK_ExpensePaymentReversal", x => new { x.AcademyId, x.PaymentId });
                    table.CheckConstraint("CK_ExpensePaymentReversal_Reason", "length(btrim(\"Reason\")) > 0");
                    table.ForeignKey(
                        name: "FK_ExpensePaymentReversal_AspNetUsers_ReversedBy",
                        column: x => x.ReversedBy,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ExpensePaymentReversal_ExpensePayment_AcademyId_PaymentId",
                        columns: x => new { x.AcademyId, x.PaymentId },
                        principalTable: "ExpensePayment",
                        principalColumns: new[] { "AcademyId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Expense_AcademyId_AccrualDate",
                table: "Expense",
                columns: new[] { "AcademyId", "AccrualDate" });

            migrationBuilder.CreateIndex(
                name: "IX_Expense_AcademyId_CategoryId",
                table: "Expense",
                columns: new[] { "AcademyId", "CategoryId" });

            migrationBuilder.CreateIndex(
                name: "IX_Expense_AcademyId_OperationId",
                table: "Expense",
                columns: new[] { "AcademyId", "OperationId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Expense_AcademyId_RecurringExpenseId_RecurringExpenseVersio~",
                table: "Expense",
                columns: new[] { "AcademyId", "RecurringExpenseId", "RecurringExpenseVersionId" });

            migrationBuilder.CreateIndex(
                name: "UX_Expense_Rule_Month",
                table: "Expense",
                columns: new[] { "AcademyId", "RecurringExpenseId", "OccurrenceMonth" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ExpenseCategory_AcademyId_NormalizedName",
                table: "ExpenseCategory",
                columns: new[] { "AcademyId", "NormalizedName" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ExpensePayment_AcademyId_ExpenseId",
                table: "ExpensePayment",
                columns: new[] { "AcademyId", "ExpenseId" },
                unique: true,
                filter: "\"Status\" = 0");

            migrationBuilder.CreateIndex(
                name: "IX_ExpensePayment_AcademyId_OperationId",
                table: "ExpensePayment",
                columns: new[] { "AcademyId", "OperationId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ExpensePayment_AcademyId_PaymentDate",
                table: "ExpensePayment",
                columns: new[] { "AcademyId", "PaymentDate" });

            migrationBuilder.CreateIndex(
                name: "IX_ExpensePayment_RecordedBy",
                table: "ExpensePayment",
                column: "RecordedBy");

            migrationBuilder.CreateIndex(
                name: "IX_ExpensePaymentReversal_AcademyId_OperationId",
                table: "ExpensePaymentReversal",
                columns: new[] { "AcademyId", "OperationId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ExpensePaymentReversal_ReversedBy",
                table: "ExpensePaymentReversal",
                column: "ReversedBy");

            migrationBuilder.CreateIndex(
                name: "IX_RecurringExpense_AcademyId_CreationOperationId",
                table: "RecurringExpense",
                columns: new[] { "AcademyId", "CreationOperationId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_RecurringExpenseVersion_AcademyId_CategoryId",
                table: "RecurringExpenseVersion",
                columns: new[] { "AcademyId", "CategoryId" });

            migrationBuilder.CreateIndex(
                name: "IX_RecurringExpenseVersion_AcademyId_OperationId",
                table: "RecurringExpenseVersion",
                columns: new[] { "AcademyId", "OperationId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_RecurringExpenseVersion_AcademyId_RuleId_Revision",
                table: "RecurringExpenseVersion",
                columns: new[] { "AcademyId", "RuleId", "Revision" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DO $$
                BEGIN
                    IF EXISTS (SELECT 1 FROM "Expense") OR EXISTS (SELECT 1 FROM "RecurringExpense") THEN
                        RAISE EXCEPTION 'Cannot remove the expense schema while it contains financial history';
                    END IF;
                END $$;
                """);
            migrationBuilder.DropTable(
                name: "ExpensePaymentReversal");

            migrationBuilder.DropTable(
                name: "ExpensePayment");

            migrationBuilder.DropTable(
                name: "Expense");

            migrationBuilder.DropTable(
                name: "RecurringExpenseVersion");

            migrationBuilder.DropTable(
                name: "ExpenseCategory");

            migrationBuilder.DropTable(
                name: "RecurringExpense");
        }
    }
}
