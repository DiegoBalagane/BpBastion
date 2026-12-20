# 0019 – Message contract versioning: additive only

## Status
Accepted (S06a).

## Problem
Integration messages in `BpBastion.Contracts` outlive a deployment: rows wait in the outbox, messages sit in queues, `_error` queues and the Quartz store, and Api and Worker may run different builds for a while. MassTransit binds by message URN (`urn:message:<namespace>:<type>`) and System.Text.Json by property name.

## Decision
- Contracts are immutable `sealed record`s of primitives (no domain types, no enums: enum-like values are strings).
- **Additive only:** a new member is optional (nullable or with a default) and consumers must accept its absence. Never rename, retype or remove a member; never rename the type or move it to another namespace (that changes the URN).
- A breaking change is a **new message type** (e.g. `AlertRaisedV2`) published next to the old one until no producer or stored message uses the old type; then the old consumer is removed.
- Ids only, no health values or PII beyond the owner's id; consumers load details by id under the owner's `UserId`.
- S13 adds a serialization snapshot test per contract (spec 5.11).

## Alternatives
Version headers with one type (consumers branch on a header; easy to forget); schema registry/Avro (spec reserves it for the optional Kafka stage).

## Consequences
Contracts accumulate optional members; removal needs the two-type migration above.
