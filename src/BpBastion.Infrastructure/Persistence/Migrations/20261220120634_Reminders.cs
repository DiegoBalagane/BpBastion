using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BpBastion.Infrastructure.Persistence.Migrations
{
    /// <summary>S08: <c>bp.ReminderSent</c>, <c>bp.TimeZoneMap</c> and <c>bp.usp_GetMissingSlots</c> (ADR 0024).</summary>
    public partial class Reminders : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ReminderSent",
                schema: "bp",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    UserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    LocalDate = table.Column<DateOnly>(type: "date", nullable: false),
                    Slot = table.Column<byte>(type: "tinyint", nullable: false),
                    DueAtUtc = table.Column<DateTime>(type: "datetime2(0)", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ReminderSent", x => x.Id);
                    table.CheckConstraint("CK_ReminderSent_Slot", "[Slot] IN (1, 2)");
                });

            migrationBuilder.CreateTable(
                name: "TimeZoneMap",
                schema: "bp",
                columns: table => new
                {
                    IanaId = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: false),
                    WindowsId = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TimeZoneMap", x => x.IanaId);
                });

            migrationBuilder.CreateIndex(
                name: "UX_ReminderSent_UserId_LocalDate_Slot",
                schema: "bp",
                table: "ReminderSent",
                columns: new[] { "UserId", "LocalDate", "Slot" },
                unique: true);

            migrationBuilder.Sql(SqlScripts.Read("012_usp_GetMissingSlots.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(SqlScripts.Read("down/S08_drop_missing_slots_proc.sql"));

            migrationBuilder.DropTable(
                name: "ReminderSent",
                schema: "bp");

            migrationBuilder.DropTable(
                name: "TimeZoneMap",
                schema: "bp");
        }
    }
}
