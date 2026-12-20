# 0017 – BR-14 history as a trigger-kept table (GDPR erasure)

## Status
Accepted (S10a). Replaces the system-versioned `bp.ReadingHistory` of ADR 0006.

## Problem
US-8 requires a hard delete including the history of corrected and removed readings. Rows of a temporal history table cannot be deleted while versioning is ON, and `SYSTEM_VERSIONING = OFF` is rejected (error 3729) while the schema-bound indexed views of S04a reference `bp.Reading`. The history also had no user id: when a session was removed (`MeasurementDay.RemoveReading` deletes empty sessions) its revisions could no longer be tied to anyone.

## Decision
- `bp.Reading` is an ordinary table with a denormalised `UserId` (stamped by `BpDbContext` on insert).
- Trigger `bp.trg_Reading_Revision` (AFTER UPDATE, DELETE) copies the old row into `bp.ReadingRevision` (`Operation` U/D, `RevisedAtUtc`, `UserId`). Not an EF entity; read by the export, deleted by the eraser.
- Migration `IdentityAndErasure` drops the S04a objects once (ADR 0012 procedure), converts the table, copies existing history that can be attributed (unattributable rows are dropped), recreates the objects and creates the trigger. It is not reversible.
- Erasure: delete the user's days (cascade; the trigger files the readings as revisions), then `DELETE FROM bp.ReadingRevision WHERE UserId = @u`, alerts and settings, then the identity account, all in one transaction.

## Alternatives
Drop and recreate the S04a views around every erasure (locks and rebuilds the index for all users); anonymisation (does not meet "hard delete"); a stored procedure toggling versioning (blocked by the views).

## Consequences
Revisions no longer carry a validity start, only the time of revision. `UserId` is not indexed on `bp.Reading`; erasure scans it (fine at home scale).
