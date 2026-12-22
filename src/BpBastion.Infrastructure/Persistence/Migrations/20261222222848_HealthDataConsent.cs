using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BpBastion.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// S19: <c>auth.HealthDataConsent</c> and reminders only for users with a consent in force (ADR 0042). Existing
    /// accounts get no row: they are asked at their next sign-in.
    /// </summary>
    public partial class HealthDataConsent : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "HealthDataConsent",
                schema: "auth",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    UserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Version = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    GrantedAtUtc = table.Column<DateTime>(type: "datetime2(3)", nullable: false),
                    WithdrawnAtUtc = table.Column<DateTime>(type: "datetime2(3)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_HealthDataConsent", x => x.Id);
                    table.ForeignKey(
                        name: "FK_HealthDataConsent_User_UserId",
                        column: x => x.UserId,
                        principalSchema: "auth",
                        principalTable: "User",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_HealthDataConsent_UserId_GrantedAtUtc",
                schema: "auth",
                table: "HealthDataConsent",
                columns: new[] { "UserId", "GrantedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "UX_HealthDataConsent_Active",
                schema: "auth",
                table: "HealthDataConsent",
                column: "UserId",
                unique: true,
                filter: "[WithdrawnAtUtc] IS NULL");

            migrationBuilder.Sql(SqlScripts.Read("013_usp_GetMissingSlots_consent.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(SqlScripts.Read("012_usp_GetMissingSlots.sql"));

            migrationBuilder.DropTable(
                name: "HealthDataConsent",
                schema: "auth");
        }
    }
}
