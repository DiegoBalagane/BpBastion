namespace BpBastion.IntegrationTests.Support;

/// <summary>Set-based synthetic history, written straight to the tables (no analysis, no events).</summary>
public static class BulkData
{
    /// <summary>Last day of every bulk history. Fixed and in the past, so nothing depends on the machine clock.</summary>
    public static readonly DateOnly LastDay = new(2025, 6, 30);

    public static DateOnly FirstDay(int days) => LastDay.AddDays(1 - days);

    /// <summary>
    /// <paramref name="days"/> consecutive days, two sessions a day, two readings a session. With
    /// <paramref name="flat"/> every reading is identical (no detector finds anything); otherwise values follow a
    /// deterministic spread.
    /// </summary>
    public static Task InsertHistoryAsync(BpFixture db, Guid userId, int days, bool flat = false)
    {
        ArgumentNullException.ThrowIfNull(db);
        return db.ExecuteAsync(
            """
            SET NOCOUNT ON; SET XACT_ABORT ON;
            SELECT TOP (@Days) CAST(ROW_NUMBER() OVER (ORDER BY (SELECT NULL)) - 1 AS int) AS N
            INTO #n FROM sys.all_objects a CROSS JOIN sys.all_objects b;

            SELECT NEWID() AS DayId, DATEADD(day, N, @First) AS LocalDate, N INTO #d FROM #n;
            SELECT NEWID() AS SessionId, d.DayId, d.LocalDate, d.N, s.Slot INTO #s
            FROM #d AS d CROSS JOIN (VALUES (CAST(1 AS tinyint)), (CAST(2 AS tinyint))) AS s (Slot);

            INSERT INTO bp.MeasurementDay (Id, UserId, LocalDate) SELECT DayId, @UserId, LocalDate FROM #d;
            INSERT INTO bp.Session (Id, DayId, Slot) SELECT SessionId, DayId, Slot FROM #s;
            INSERT INTO bp.Reading (Id, SessionId, UserId, Systolic, Diastolic, Pulse, MeasuredAtUtc, Ordinal, IsBackfilled, Note)
            SELECT NEWID(), s.SessionId, @UserId,
                   CASE WHEN @Flat = 1 THEN 120 ELSE 112 + (s.N * 37 + o.Ordinal * 11 + s.Slot * 5) % 21 END,
                   CASE WHEN @Flat = 1 THEN 78 ELSE 70 + (s.N * 13 + o.Ordinal * 7 + s.Slot * 3) % 15 END,
                   60 + (s.N * 7 + o.Ordinal) % 25,
                   DATEADD(minute, o.Ordinal, DATEADD(hour, CASE s.Slot WHEN 1 THEN 5 ELSE 18 END, CAST(s.LocalDate AS datetime2(3)))),
                   o.Ordinal, 0, NULL
            FROM #s AS s CROSS JOIN (VALUES (1), (2)) AS o (Ordinal);
            DROP TABLE #n, #d, #s;
            """,
            new { UserId = userId, Days = days, First = FirstDay(days).ToDateTime(TimeOnly.MinValue), Flat = flat });
    }
}
