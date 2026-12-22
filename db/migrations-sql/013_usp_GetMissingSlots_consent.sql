-- Replaces 012 (ADR 0042): only users whose consent to processing health data is in force are reminded.
-- New parameter @ConsentVersion; everything else is unchanged.
-- bp.usp_GetMissingSlots: slots that are overdue (BR-12) and have neither a session nor a reminder, for ALL users in
-- one set-based statement (spec 5.4.C, 5.7; ADR 0024). Called every minute by the Worker's Quartz job.
--
-- Semantics:
--   * A slot of local date D is overdue when  D + slotTime + grace (local wall clock)  <  @AsOfUtc  (strictly after,
--     like GetDayHandler's "now > overdueAt"). The local deadline becomes a UTC instant with AT TIME ZONE.
--   * It is returned only while  @AsOfUtc <= deadline + @MaxOverdueMinutes : a reminder hours late is noise.
--   * Candidate local dates are the user's local today and the two days before it. With grace <= 24 h and
--     @MaxOverdueMinutes <= 2 days that covers every deadline that can still be in the window.
--   * A slot with a session (vw_SessionTotals, one clustered seek) or an existing bp.ReminderSent row is excluded.
--   * Users with ReminderOptOut, with a zone that has no row in bp.TimeZoneMap (or none in sys.time_zone_info), or who
--     registered after the slot's start (slot time) are excluded. Users without a settings row use the @Default* values.
--   * AT TIME ZONE takes Windows zone names only; the IANA id stored in settings is mapped through bp.TimeZoneMap (ADR 0024).
--   * Local times inside a DST gap or overlap resolve the way SQL Server resolves them (gap: standard offset, overlap:
--     standard time); a slot time of 02:00-03:00 on a spring-forward day is therefore one hour "early". See ADR 0024.
-- Result columns: UserId, LocalDate, Slot (1 morning, 2 evening), DeadlineUtc. Ordered by deadline, at most @MaxRows rows.
CREATE OR ALTER PROCEDURE bp.usp_GetMissingSlots
    @AsOfUtc                datetime2(0),
    @DefaultTimeZoneId      varchar(64) = 'Europe/Warsaw',
    @DefaultMorningSlotTime time(0)     = '07:00:00',
    @DefaultEveningSlotTime time(0)     = '20:00:00',
    @DefaultGraceMinutes    int         = 120,
    @MaxOverdueMinutes      int         = 720,
    @MaxRows                int         = 1000,
    @ConsentVersion         nvarchar(20) = NULL
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    BEGIN TRY
        IF @ConsentVersion IS NULL
            THROW 50024, 'usp_GetMissingSlots: @ConsentVersion is required.', 1;
        IF @AsOfUtc IS NULL
            THROW 50020, 'usp_GetMissingSlots: @AsOfUtc is required.', 1;
        IF @MaxOverdueMinutes IS NULL OR @MaxOverdueMinutes < 1 OR @MaxOverdueMinutes > 2880
            THROW 50021, 'usp_GetMissingSlots: @MaxOverdueMinutes must be between 1 and 2880.', 1;
        IF @MaxRows IS NULL OR @MaxRows < 1
            THROW 50022, 'usp_GetMissingSlots: @MaxRows must be positive.', 1;
        IF @DefaultTimeZoneId IS NULL OR @DefaultMorningSlotTime IS NULL OR @DefaultEveningSlotTime IS NULL
           OR @DefaultGraceMinutes IS NULL OR @DefaultGraceMinutes < 0 OR @DefaultGraceMinutes > 1440
            THROW 50023, 'usp_GetMissingSlots: defaults are required and grace must be 0-1440 minutes.', 1;

        WITH Subjects AS (
            SELECT u.Id                                                          AS UserId,
                   u.CreatedAtUtc,
                   tz.name                                                       AS WindowsZone,
                   COALESCE(s.MorningSlotTime, @DefaultMorningSlotTime)          AS MorningTime,
                   COALESCE(s.EveningSlotTime, @DefaultEveningSlotTime)          AS EveningTime,
                   COALESCE(s.GraceMinutes, @DefaultGraceMinutes)                AS GraceMinutes
            FROM auth.[User] AS u
            LEFT JOIN bp.UserSettings AS s ON s.UserId = u.Id
            INNER JOIN bp.TimeZoneMap AS m ON m.IanaId = COALESCE(s.TimeZoneId, @DefaultTimeZoneId)
            INNER JOIN sys.time_zone_info AS tz ON tz.name COLLATE DATABASE_DEFAULT = m.WindowsId COLLATE DATABASE_DEFAULT
            WHERE COALESCE(s.ReminderOptOut, 0) = 0
              AND EXISTS (SELECT 1 FROM auth.HealthDataConsent AS hc
                          WHERE hc.UserId = u.Id AND hc.WithdrawnAtUtc IS NULL AND hc.Version = @ConsentVersion)
        ),
        LocalToday AS (
            SELECT sj.*,
                   CAST(CAST(@AsOfUtc AS datetimeoffset(0)) AT TIME ZONE sj.WindowsZone AS date) AS Today
            FROM Subjects AS sj
        ),
        Candidates AS (
            SELECT l.UserId, l.CreatedAtUtc, l.WindowsZone, l.GraceMinutes,
                   DATEADD(day, -b.Back, l.Today) AS LocalDate,
                   sl.Slot, sl.SlotTime
            FROM LocalToday AS l
            CROSS APPLY (VALUES (0), (1), (2)) AS b(Back)
            CROSS APPLY (VALUES (CAST(1 AS tinyint), l.MorningTime), (CAST(2 AS tinyint), l.EveningTime)) AS sl(Slot, SlotTime)
        ),
        SlotStart AS (
            SELECT c.*,
                   DATEADD(second, DATEDIFF(second, CAST('00:00:00' AS time(0)), c.SlotTime), CAST(c.LocalDate AS datetime2(0))) AS StartLocal
            FROM Candidates AS c
        ),
        Timed AS (
            SELECT x.UserId, x.CreatedAtUtc, x.LocalDate, x.Slot,
                   CAST((x.StartLocal AT TIME ZONE x.WindowsZone) AT TIME ZONE 'UTC' AS datetime2(0)) AS StartUtc,
                   CAST((DATEADD(minute, x.GraceMinutes, x.StartLocal) AT TIME ZONE x.WindowsZone) AT TIME ZONE 'UTC' AS datetime2(0)) AS DeadlineUtc
            FROM SlotStart AS x
        )
        SELECT TOP (@MaxRows)
               t.UserId, t.LocalDate, t.Slot, t.DeadlineUtc
        FROM Timed AS t
        WHERE t.DeadlineUtc < @AsOfUtc
          AND @AsOfUtc <= DATEADD(minute, @MaxOverdueMinutes, t.DeadlineUtc)
          AND t.CreatedAtUtc <= t.StartUtc
          AND NOT EXISTS (SELECT 1 FROM bp.vw_SessionTotals AS st WITH (NOEXPAND)
                          WHERE st.UserId = t.UserId AND st.LocalDate = t.LocalDate AND st.Slot = t.Slot)
          AND NOT EXISTS (SELECT 1 FROM bp.ReminderSent AS rs
                          WHERE rs.UserId = t.UserId AND rs.LocalDate = t.LocalDate AND rs.Slot = t.Slot)
        ORDER BY t.DeadlineUtc, t.UserId, t.Slot;
    END TRY
    BEGIN CATCH
        THROW;
    END CATCH;
END;
