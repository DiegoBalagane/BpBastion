using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BpBastion.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// S04a: read-side T-SQL objects (spec 5.7), applied from embedded <c>db/migrations-sql</c> files (ADR 0011).
    /// Order follows the dependencies; scripts with several batches separate them with GO, which EF splits on.
    /// </summary>
    public partial class StatisticsObjects : Migration
    {
        private static readonly string[] UpScripts =
        [
            "001_vw_SessionTotals.sql",
            "002_vw_SessionAverage.sql",
            "003_vw_DailyStats.sql",
            "004_vw_Rolling.sql",
            "005_fn_ProtocolWindow.sql",
            "006_fn_VariabilityIndices.sql",
            "007_fn_Percentiles.sql",
        ];

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            foreach (var script in UpScripts)
            {
                migrationBuilder.Sql(SqlScripts.Read(script));
            }
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(SqlScripts.Read("down/S04a_drop_stats_objects.sql"));
        }
    }
}
