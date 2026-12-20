using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BpBastion.Infrastructure.Persistence.Migrations
{
    /// <summary>S07b: <c>bp.usp_GetDoctorReportData</c> (spec 5.7) from the embedded script, ADR 0023.</summary>
    public partial class ReportDataProcedure : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(SqlScripts.Read("011_usp_GetDoctorReportData.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(SqlScripts.Read("down/S07b_drop_report_proc.sql"));
        }
    }
}
