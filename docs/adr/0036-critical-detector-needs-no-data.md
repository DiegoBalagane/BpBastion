# 0036. The critical-threshold detector runs on an empty window

- Status: accepted
- Date: 2026-12-22
- Amends ADR 0015.

## Context

A detector that returns InsufficientData cannot supersede alerts (ADR 0015). The critical detector declared a minimum of
one reading, so removing the only reading of the window left its Critical alert open: the 112 warning outlived the data.

## Decision

`critical-threshold` declares `MinimumData.None`. It compares single readings with a threshold and needs no history, so
"no readings" is a complete answer. It reports itself as evaluated and the alerts of the removed reading become
Superseded (Acknowledged alerts stay untouched, as before). BR-9 is unchanged: nothing is ever raised without a reading.

## Alternatives

- Superseding on the `ReadingRemoved` event directly: a second withdrawal path beside the reconciliation.
- Letting every detector supersede when the window is empty or short: for streak and jump alerts, too little data does
  not prove the finding wrong.

## Consequences

`elevated-streak`, `jump-vs-baseline` and the ML detectors keep the ADR 0015 rule: when removals push the window below
their minimum, their Warning or Info alerts stay until acknowledged. Alerts stored before this change are withdrawn only
when an analysis of their date runs again.
