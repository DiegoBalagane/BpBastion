# 0038. Retention of report files and reminder keys

- Status: accepted
- Date: 2026-12-22

## Context

Report PDFs lived until account deletion and `bp.ReminderSent` grew without bound (open points of S07b and S08). Both are
derived: a report can be generated again, and a reminder key matters only while its slot can still be reminded.

## Decision

- A daily Quartz job in the Worker (`Retention:HourUtc`, default 02:30 UTC; a missed run fires once at start-up).
- Reports in `Completed` or `Failed`, last changed more than `Retention:ReportDays` (90, owner's choice) ago: the PDF
  and the data snapshot are deleted first, then the row, in batches. A crash in between is repaired by the next run.
- `bp.ReminderSent` rows older than `Retention:ReminderSentDays` (30) are deleted in one statement. The minimum is 7
  days, far beyond the 2-day ceiling of `Reminders:MaxOverdue`, so a deleted key cannot repeat a reminder.
- 0 disables a period. Time comes from `TimeProvider`. No migration: both queries scan small tables once a day.

## Alternatives

- File-system age instead of the saga row: would leave rows that offer a download which answers 404.
- Keeping the row and only the files: the list would keep growing, and the task asks for file and entry.

## Consequences

An expired report disappears from the list and its download answers 404. A new request with the same report id would
start a new report. A file that cannot be deleted (locked on Windows) fails the run, which is retried the next day.
