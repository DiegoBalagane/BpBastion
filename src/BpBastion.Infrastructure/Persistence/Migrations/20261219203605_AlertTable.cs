using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BpBastion.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AlertTable : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "Alert",
                schema: "bp",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    UserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    DetectorId = table.Column<string>(type: "varchar(64)", nullable: false),
                    Type = table.Column<byte>(type: "tinyint", nullable: false),
                    Severity = table.Column<byte>(type: "tinyint", nullable: false),
                    WindowFrom = table.Column<DateOnly>(type: "date", nullable: false),
                    WindowTo = table.Column<DateOnly>(type: "date", nullable: false),
                    OccurredAtUtc = table.Column<DateTime>(type: "datetime2(3)", nullable: false),
                    Explanation = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: false),
                    Evidence = table.Column<string>(type: "nvarchar(2000)", nullable: false),
                    Status = table.Column<byte>(type: "tinyint", nullable: false),
                    DedupKey = table.Column<string>(type: "varchar(160)", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", nullable: false),
                    AcknowledgedAtUtc = table.Column<DateTime>(type: "datetime2(3)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Alert", x => x.Id);
                    table.CheckConstraint("CK_Alert_EvidenceJson", "ISJSON([Evidence]) = 1");
                    table.CheckConstraint("CK_Alert_Status", "[Status] IN (1, 2)");
                    table.CheckConstraint("CK_Alert_WindowOrdered", "[WindowFrom] <= [WindowTo]");
                });

            migrationBuilder.CreateIndex(
                name: "IX_Alert_UserId_Status_OccurredAtUtc",
                schema: "bp",
                table: "Alert",
                columns: new[] { "UserId", "Status", "OccurredAtUtc" },
                descending: new[] { false, false, true });

            migrationBuilder.CreateIndex(
                name: "UX_Alert_DedupKey",
                schema: "bp",
                table: "Alert",
                column: "DedupKey",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "Alert",
                schema: "bp");
        }
    }
}
