-- S10a / ADR 0017: BR-14 history as an ordinary table kept by a trigger, replacing the system-versioned
-- bp.ReadingHistory. Temporal history cannot be erased per user while schema-bound indexed views reference
-- bp.Reading, so GDPR erasure (DELETE ... WHERE UserId) needs a plain table. Not an EF entity: written by the
-- trigger, read by the export, deleted by the eraser.
IF OBJECT_ID(N'bp.ReadingRevision', N'U') IS NULL
BEGIN
    CREATE TABLE bp.ReadingRevision
    (
        Id            bigint IDENTITY(1, 1) NOT NULL CONSTRAINT PK_ReadingRevision PRIMARY KEY,
        ReadingId     uniqueidentifier NOT NULL,
        SessionId     uniqueidentifier NOT NULL,
        UserId        uniqueidentifier NOT NULL,
        Ordinal       int              NOT NULL,
        MeasuredAtUtc datetime2(3)     NOT NULL,
        Systolic      int              NOT NULL,
        Diastolic     int              NOT NULL,
        Pulse         int              NULL,
        Note          nvarchar(500)    NULL,
        IsBackfilled  bit              NOT NULL,
        Operation     char(1)          NOT NULL CONSTRAINT CK_ReadingRevision_Operation CHECK (Operation IN ('U', 'D')),
        RevisedAtUtc  datetime2(3)     NOT NULL
    );
    CREATE INDEX IX_ReadingRevision_UserId ON bp.ReadingRevision (UserId);
END;
GO
