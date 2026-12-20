using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BpBastion.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class ReportSaga : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ReportSagaState",
                schema: "bp",
                columns: table => new
                {
                    CorrelationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CurrentState = table.Column<string>(type: "varchar(32)", nullable: false),
                    UserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    RangeFrom = table.Column<DateOnly>(type: "date", nullable: false),
                    RangeTo = table.Column<DateOnly>(type: "date", nullable: false),
                    RequestedAtUtc = table.Column<DateTime>(type: "datetime2(3)", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", nullable: false),
                    CompletedAtUtc = table.Column<DateTime>(type: "datetime2(3)", nullable: true),
                    FailedAtUtc = table.Column<DateTime>(type: "datetime2(3)", nullable: true),
                    FailureCode = table.Column<string>(type: "varchar(32)", nullable: true),
                    FailedStep = table.Column<string>(type: "varchar(16)", nullable: true),
                    FailureDetail = table.Column<string>(type: "varchar(200)", nullable: true),
                    DataKey = table.Column<string>(type: "nvarchar(260)", nullable: true),
                    PdfKey = table.Column<string>(type: "nvarchar(260)", nullable: true),
                    TimeoutTokenId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ReportSagaState", x => x.CorrelationId);
                    table.CheckConstraint("CK_ReportSagaState_RangeOrdered", "[RangeFrom] <= [RangeTo]");
                });

            migrationBuilder.CreateIndex(
                name: "IX_ReportSagaState_UserId_RequestedAtUtc",
                schema: "bp",
                table: "ReportSagaState",
                columns: new[] { "UserId", "RequestedAtUtc" },
                descending: new[] { false, true });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ReportSagaState",
                schema: "bp");
        }
    }
}
