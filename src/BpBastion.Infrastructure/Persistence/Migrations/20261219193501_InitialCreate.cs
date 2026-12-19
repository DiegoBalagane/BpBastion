using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BpBastion.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class InitialCreate : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "bp");

            migrationBuilder.CreateTable(
                name: "MeasurementDay",
                schema: "bp",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    UserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    LocalDate = table.Column<DateOnly>(type: "date", nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MeasurementDay", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "UserSettings",
                schema: "bp",
                columns: table => new
                {
                    UserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TimeZoneId = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: false),
                    MorningSlotTime = table.Column<TimeOnly>(type: "time(0)", nullable: false),
                    EveningSlotTime = table.Column<TimeOnly>(type: "time(0)", nullable: false),
                    GraceMinutes = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_UserSettings", x => x.UserId);
                    table.CheckConstraint("CK_UserSettings_GraceMinutes", "[GraceMinutes] BETWEEN 0 AND 1440");
                });

            migrationBuilder.CreateTable(
                name: "Session",
                schema: "bp",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Slot = table.Column<byte>(type: "tinyint", nullable: false),
                    DayId = table.Column<Guid>(type: "uniqueidentifier", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Session", x => x.Id);
                    table.CheckConstraint("CK_Session_Slot", "[Slot] IN (1, 2)");
                    table.ForeignKey(
                        name: "FK_Session_MeasurementDay_DayId",
                        column: x => x.DayId,
                        principalSchema: "bp",
                        principalTable: "MeasurementDay",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "ThresholdProfile",
                schema: "bp",
                columns: table => new
                {
                    UserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    NormalSystolicBelow = table.Column<int>(type: "int", nullable: false),
                    NormalDiastolicBelow = table.Column<int>(type: "int", nullable: false),
                    ElevatedSystolicFrom = table.Column<int>(type: "int", nullable: false),
                    ElevatedDiastolicFrom = table.Column<int>(type: "int", nullable: false),
                    CriticalSystolicFrom = table.Column<int>(type: "int", nullable: false),
                    CriticalDiastolicFrom = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ThresholdProfile", x => x.UserId);
                    table.CheckConstraint("CK_ThresholdProfile_Diastolic", "[NormalDiastolicBelow] <= [ElevatedDiastolicFrom] AND [ElevatedDiastolicFrom] < [CriticalDiastolicFrom] AND [NormalDiastolicBelow] BETWEEN 30 AND 160 AND [CriticalDiastolicFrom] BETWEEN 30 AND 160");
                    table.CheckConstraint("CK_ThresholdProfile_Systolic", "[NormalSystolicBelow] <= [ElevatedSystolicFrom] AND [ElevatedSystolicFrom] < [CriticalSystolicFrom] AND [NormalSystolicBelow] BETWEEN 60 AND 260 AND [CriticalSystolicFrom] BETWEEN 60 AND 260");
                    table.ForeignKey(
                        name: "FK_ThresholdProfile_UserSettings_UserId",
                        column: x => x.UserId,
                        principalSchema: "bp",
                        principalTable: "UserSettings",
                        principalColumn: "UserId",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "Reading",
                schema: "bp",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    MeasuredAtUtc = table.Column<DateTime>(type: "datetime2(3)", nullable: false),
                    IsBackfilled = table.Column<bool>(type: "bit", nullable: false),
                    Ordinal = table.Column<int>(type: "int", nullable: false),
                    SessionId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ValidFrom = table.Column<DateTime>(type: "datetime2", nullable: false)
                        .Annotation("SqlServer:TemporalIsPeriodStartColumn", true),
                    ValidTo = table.Column<DateTime>(type: "datetime2", nullable: false)
                        .Annotation("SqlServer:TemporalIsPeriodEndColumn", true),
                    Note = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    Pulse = table.Column<int>(type: "int", nullable: true),
                    Diastolic = table.Column<int>(type: "int", nullable: false),
                    Systolic = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Reading", x => x.Id);
                    table.CheckConstraint("CK_Reading_Diastolic", "[Diastolic] BETWEEN 30 AND 160");
                    table.CheckConstraint("CK_Reading_Ordinal", "[Ordinal] >= 1");
                    table.CheckConstraint("CK_Reading_Pulse", "[Pulse] IS NULL OR [Pulse] BETWEEN 30 AND 220");
                    table.CheckConstraint("CK_Reading_Systolic", "[Systolic] BETWEEN 60 AND 260");
                    table.CheckConstraint("CK_Reading_SystolicAboveDiastolic", "[Systolic] > [Diastolic]");
                    table.ForeignKey(
                        name: "FK_Reading_Session_SessionId",
                        column: x => x.SessionId,
                        principalSchema: "bp",
                        principalTable: "Session",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                })
                .Annotation("SqlServer:IsTemporal", true)
                .Annotation("SqlServer:TemporalHistoryTableName", "ReadingHistory")
                .Annotation("SqlServer:TemporalHistoryTableSchema", "bp")
                .Annotation("SqlServer:TemporalPeriodEndColumnName", "ValidTo")
                .Annotation("SqlServer:TemporalPeriodStartColumnName", "ValidFrom");

            migrationBuilder.CreateIndex(
                name: "UX_MeasurementDay_UserId_LocalDate",
                schema: "bp",
                table: "MeasurementDay",
                columns: new[] { "UserId", "LocalDate" },
                unique: true)
                .Annotation("SqlServer:Include", new[] { "Id" });

            // Hand-written: covering index (EF cannot INCLUDE complex-type columns). See ReadingConfiguration.
            migrationBuilder.Sql(
                "CREATE NONCLUSTERED INDEX [IX_Reading_SessionId] ON [bp].[Reading] ([SessionId]) "
                + "INCLUDE ([Systolic], [Diastolic], [Pulse], [MeasuredAtUtc], [Ordinal]);");

            migrationBuilder.CreateIndex(
                name: "UX_Session_DayId_Slot",
                schema: "bp",
                table: "Session",
                columns: new[] { "DayId", "Slot" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "Reading",
                schema: "bp")
                .Annotation("SqlServer:IsTemporal", true)
                .Annotation("SqlServer:TemporalHistoryTableName", "ReadingHistory")
                .Annotation("SqlServer:TemporalHistoryTableSchema", "bp")
                .Annotation("SqlServer:TemporalPeriodEndColumnName", "ValidTo")
                .Annotation("SqlServer:TemporalPeriodStartColumnName", "ValidFrom");

            migrationBuilder.DropTable(
                name: "ThresholdProfile",
                schema: "bp");

            migrationBuilder.DropTable(
                name: "Session",
                schema: "bp");

            migrationBuilder.DropTable(
                name: "UserSettings",
                schema: "bp");

            migrationBuilder.DropTable(
                name: "MeasurementDay",
                schema: "bp");
        }
    }
}
