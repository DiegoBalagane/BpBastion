using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BpBastion.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AlertSuperseded : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_Alert_Status",
                schema: "bp",
                table: "Alert");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Alert_Status",
                schema: "bp",
                table: "Alert",
                sql: "[Status] IN (1, 2, 3)");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_Alert_Status",
                schema: "bp",
                table: "Alert");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Alert_Status",
                schema: "bp",
                table: "Alert",
                sql: "[Status] IN (1, 2)");
        }
    }
}
