using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Academy.Infrastructure.Persistence.Migrations.Business
{
    /// <inheritdoc />
    public partial class SessionCancellation : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "CancellationReason",
                table: "ClassSession",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "CancelledAt",
                table: "ClassSession",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "CancelledBy",
                table: "ClassSession",
                type: "text",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_ClassSession_CancelledBy",
                table: "ClassSession",
                column: "CancelledBy");

            migrationBuilder.AddForeignKey(
                name: "FK_ClassSession_AspNetUsers_CancelledBy",
                table: "ClassSession",
                column: "CancelledBy",
                principalTable: "AspNetUsers",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_ClassSession_AspNetUsers_CancelledBy",
                table: "ClassSession");

            migrationBuilder.DropIndex(
                name: "IX_ClassSession_CancelledBy",
                table: "ClassSession");

            migrationBuilder.DropColumn(
                name: "CancellationReason",
                table: "ClassSession");

            migrationBuilder.DropColumn(
                name: "CancelledAt",
                table: "ClassSession");

            migrationBuilder.DropColumn(
                name: "CancelledBy",
                table: "ClassSession");
        }
    }
}
