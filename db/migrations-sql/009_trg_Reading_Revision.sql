-- S10a / ADR 0017: keeps BR-14 history in bp.ReadingRevision (created by 008). Needs bp.Reading.UserId.
CREATE OR ALTER TRIGGER bp.trg_Reading_Revision ON bp.Reading AFTER UPDATE, DELETE AS
BEGIN
    SET NOCOUNT ON;
    INSERT INTO bp.ReadingRevision
        (ReadingId, SessionId, UserId, Ordinal, MeasuredAtUtc, Systolic, Diastolic, Pulse, Note, IsBackfilled, Operation, RevisedAtUtc)
    SELECT d.Id, d.SessionId, d.UserId, d.Ordinal, d.MeasuredAtUtc, d.Systolic, d.Diastolic, d.Pulse, d.Note, d.IsBackfilled,
           IIF(EXISTS (SELECT 1 FROM inserted), 'U', 'D'), SYSUTCDATETIME()
    FROM deleted AS d;
END;
GO
