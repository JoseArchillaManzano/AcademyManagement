using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Academy.Infrastructure.Persistence.Migrations.Directory
{
    /// <inheritdoc />
    public partial class OwnerMfaRecoveryAudit : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "OwnerMfaResets",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    AcademyId = table.Column<Guid>(type: "uuid", nullable: false),
                    UserId = table.Column<string>(type: "text", nullable: false),
                    Operator = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    VerificationReference = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    OccurredAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_OwnerMfaResets", x => x.Id);
                    table.ForeignKey(
                        name: "FK_OwnerMfaResets_AspNetUsers_UserId",
                        column: x => x.UserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_OwnerMfaResets_Organizations_AcademyId",
                        column: x => x.AcademyId,
                        principalTable: "Organizations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_OwnerMfaResets_AcademyId",
                table: "OwnerMfaResets",
                column: "AcademyId");

            migrationBuilder.CreateIndex(
                name: "IX_OwnerMfaResets_UserId",
                table: "OwnerMfaResets",
                column: "UserId");

            migrationBuilder.Sql("""
                CREATE FUNCTION reject_owner_mfa_reset_mutation() RETURNS trigger LANGUAGE plpgsql AS $$
                BEGIN
                    RAISE EXCEPTION 'Owner MFA reset audit is immutable.';
                END;
                $$;

                CREATE TRIGGER "TR_OwnerMfaResets_Immutable"
                BEFORE UPDATE OR DELETE ON "OwnerMfaResets"
                FOR EACH ROW EXECUTE FUNCTION reject_owner_mfa_reset_mutation();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DO $$
                BEGIN
                    IF EXISTS (SELECT 1 FROM "OwnerMfaResets") THEN
                        RAISE EXCEPTION 'Cannot remove recorded owner MFA reset audit.';
                    END IF;
                END;
                $$;
                """);

            migrationBuilder.DropTable(
                name: "OwnerMfaResets");
            migrationBuilder.Sql("DROP FUNCTION reject_owner_mfa_reset_mutation();");
        }
    }
}
