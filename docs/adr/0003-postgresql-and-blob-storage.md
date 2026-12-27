# 0003 — PostgreSQL + Blob Storage (not Cosmos DB)

Status: accepted · Date: 2026-12-27

## Context

The system stores two very different things: structured records (case files, evidence metadata, custody events,
anchor batches, proposals) and large immutable files that must be streamed, with Range support for video. The
custody log has hard integrity requirements: a gapless sequence, a single successor per event, append-only.

## Decision

- **PostgreSQL** (EF Core 10) for all structured data, **Blob Storage** (Azurite locally) for file content, with one
  container per case file and `blob name = SHA-256`.
- Integrity rules are enforced by the database, not only by code:
  - `BEFORE UPDATE / DELETE / TRUNCATE` triggers on `custody_events` raise, so even code with full DML grants cannot
    rewrite history (the tampering tests switch the trigger off deliberately to prove the *chain* catches it next).
  - A unique index on `PreviousHash` allows one successor per event, so the chain cannot fork.
  - A unique index on `(case file, SHA-256)` arbitrates concurrent duplicate uploads.
  - A PostgreSQL transaction-scoped advisory lock serialises appends so sequence numbers are gapless.
- The event is written in the **same transaction** as the change it describes, and the anchor batch is created
  with the same outbox pattern.

## Alternatives considered

| Option | Why not |
|---|---|
| Cosmos DB | No multi-row transactions across partitions, no triggers, no unique-successor constraint, no advisory locks. The gapless chain and "event and change commit together" would move into application code. |
| Files in the database (`bytea` / large objects) | Streaming and Range reads of large videos are much better served by blob storage; keeps the database small and backups cheap. |
| Event sourcing store | The log is an audit trail, not the source of truth for state; the extra machinery adds nothing here. |

## Consequences

- Relational integrity and constraints do real work, and are explainable in an interview.
- The custody chain is a single serialised writer path. Accepted (ADR 0001).
- Two stores must stay consistent: blobs are content-addressed and uploaded to a temporary name, then copied
  server-side to the final name, so a failed upload leaves no half-registered evidence and identical concurrent
  uploads cannot corrupt each other.
- A database administrator can still disable the triggers; this is by design detected by the hash chain and, beyond
  that, by the on-chain roots (ADR 0001).
