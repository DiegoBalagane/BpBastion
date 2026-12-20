# T-SQL reference fixtures

Checks for the read-side objects in `db/migrations-sql` (ADR 0012, ADR 0013). They become the fixtures of the S13 T-SQL integration tests.

| File | Purpose |
|---|---|
| `generate.mjs` | Defines the dataset and computes the expected values in JavaScript, independently of the T-SQL objects. Writes the two files below. |
| `01_dataset.sql` | Generated. Deterministic fixture: user A (10 days with data, gaps, a 3-reading session, missing pulses) and user B (isolation guard). Re-runnable. |
| `02_expected.sql` | Generated. Expected values in temp tables. |
| `03_compare.sql` | Prints PASS/FAIL per object and THROWs on any failure. |
| `04_report_call.sql`, `verify_report.mjs` | S07b: calls `bp.usp_GetDoctorReportData` for six cases; the script parses the five result sets and compares them with values computed in JavaScript (`node db/reference/verify_report.mjs [database] [container]`, needs Docker, reads the SA password from `deploy/.env`, prints PASS/FAIL, exit code 1 on failure). Run `01_dataset.sql` is done by the script itself. |
| `verify_missing_slots.mjs` | S08: builds its own fixture users (zones, slot times, grace, opt-out, sessions, reminders, late registration), calls `bp.usp_GetMissingSlots` for 11 "as of" instants (DST days, boundaries, window cut-off) and compares the rows with values computed in JavaScript (`node db/reference/verify_missing_slots.mjs [database] [container]`, same prerequisites as `verify_report.mjs`, removes its fixture users at the end). |
| `dataset.mjs` | Shared fixture definition (sessions, alerts, helpers) used by `generate.mjs` and `verify_report.mjs`. |
| `perf/10_perf_dataset.sql` | 5-year synthetic dataset (10 users, 36.5k sessions). |
| `perf/11_perf_queries.sql` | Representative queries with `STATISTICS IO, TIME, PROFILE`. |

Run 01, 02 and 03 **on one connection**, since the temp tables live in the session. The database must have the migrations applied. `sqlcmd` needs `-I` (QUOTED_IDENTIFIER ON) because the tables back an indexed view:

```sh
node db/reference/generate.mjs     # only after changing the dataset or the semantics
cat db/reference/0[123]_*.sql | docker exec -i -e SQLCMDPASSWORD=... bpbastion-mssql-1 \
  /opt/mssql-tools18/bin/sqlcmd -S localhost -U sa -C -I -b -d <database>
```

Never run the fixtures against a database with real data. They delete and re-create their own fixed user IDs only (`f1f1f1f1-0000-4000-8000-00000000000a`, `…0b`, `33333333-0000-0000-0000-0000000000NN`); none of them is the `DevAuth` user.
