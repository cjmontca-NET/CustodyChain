# Custody log

The custody log is the tamper-evident record of everything that happens to an evidence item. It is
**append-only** and **hash-chained**: altering or removing any past event breaks every hash after it.
From phase 4 the event hashes are also batched into Merkle trees whose roots are anchored on a public
blockchain, so even the operator cannot rewrite history unnoticed.

## What is recorded

| Action | When | Item id | Details |
|---|---|---|---|
| `Registered` | evidence uploaded, or a redacted copy created | item | `fileName`, `contentType`, `sha256`, `sizeBytes`; for a copy also `derivedFrom` |
| `Downloaded` / `Viewed` | content read (`/content`, `?preview=true` = `Viewed`; also an AI analysis, with `reason` = `analysis`) | item | `sha256`, optional `reason` |
| `Transferred` | custodian changed | item | `from`, `to` |
| `Sealed` | case file sealed | *null* (case-level) | `reference`, `evidenceCount` |
| `RedactionProposed` | an analysis found personal data (actor = who asked for it) | item | `proposalId`, `findings`, `types` (counts per kind, never the data) |
| `Classified` | a person approved the AI's category (actor = the approver) | item | `category`, `proposalId`, `proposedBy`, optional `previous` |
| `RedactionApproved` | a person approved a redaction (actor = the approver) | original item | `derivedItemId`, `derivedSha256`, `findings`, `proposalId`, `proposedBy` |
| `Exported` | reserved | item | — |

Rules worth knowing:

- Listing metadata (`GET /api/case-files/{id}`, `GET /api/evidence/{id}`) never creates events (business rule 5).
- An event is committed **in the same transaction** as the change it describes. A rejected upload (duplicate,
  sealed, hash mismatch) leaves no event; a content read is logged **before** the first byte is returned.
- HTTP Range follow-ups do not flood the log: only a request that starts at byte 0 (or has no `Range`) is
  recorded, and conditional requests (`If-None-Match` / `If-Modified-Since`) are not.
- `GET /api/evidence/{id}/custody` returns the item's events plus the case-level events (e.g. `Sealed`) of its case file.
- Transferring is allowed on a sealed case file: rule 3 forbids new evidence and redactions, not moving custody.
- The actor is the signed-in user's Keycloak `preferred_username` (see [auth.md](auth.md)).

## One global chain

There is a single chain for the whole system (not one per case file), because anchoring batches ranges of
sequence numbers. Appending is serialised with a PostgreSQL transaction-scoped advisory lock: the writer takes
the lock, reads the last event, assigns `Sequence = last + 1`, links it and inserts, all in the business
transaction. Sequence numbers are therefore **gapless** and the chain cannot fork (a unique index on
`PreviousHash` enforces a single successor per event). The price is that custody writes are serialised;
that is fine for a case-management workload and keeps the chain trivially verifiable.

## Event hash

```
Hash = SHA-256( UTF-8 bytes of the canonical JSON of the event, which includes previousHash )
```

The first event has `sequence = 1` and `previousHash = 64 × "0"`.

### Canonical JSON

Anyone must be able to reproduce the exact bytes, in any language:

- one JSON object, **no whitespace**, UTF-8 without BOM;
- keys in **ascending ordinal order**: `action, actor, caseFileId, details, evidenceItemId, id, occurredAt, previousHash, sequence`
  (keys inside `details` are sorted the same way; all `details` values are strings);
- `sequence` is an integer; `evidenceItemId` is `null` for case-level events; GUIDs are lowercase `D` format;
- `occurredAt` is UTC with **exactly six fractional digits** and a `Z`: `2027-03-01T08:30:15.000000Z`
  (microseconds, because PostgreSQL stores microseconds — the value is truncated when the event is created);
- strings escape **only** `"` → `\"`, `\` → `\\`, `\b \f \n \r \t`, and any other control character below U+0020 as
  lowercase `\u00xx`. Everything else (`<`, `&`, accents, emoji…) is written raw as UTF-8. These are the string rules of RFC 8785.

Example (line breaks added for reading; the real input has none):

```json
{"action":"Registered","actor":"investigator","caseFileId":"6f1c…","details":{"contentType":"application/pdf",
"fileName":"report.pdf","sha256":"9a0b…","sizeBytes":"2048"},"evidenceItemId":"c3d4…","id":"0e7a…",
"occurredAt":"2027-03-01T08:30:15.123456Z","previousHash":"0000…0000","sequence":1}
```

`details` is stored as `text`, **not** `jsonb`: jsonb reorders keys and changes whitespace, which would change
the hashed bytes.

The format is pinned by golden tests in `Evidence.Domain.Tests/CustodyChainTests.cs`. Changing it is a breaking
change for every event already written (and anchored), so it requires a versioned format, never an edit.

## Verifying

**Server-side:** `GET /api/custody/verify` walks the whole chain in batches (constant memory) and returns

```json
{ "isValid": false, "eventsChecked": 2, "firstInvalidSequence": 3, "reason": "HashMismatch" }
```

| Reason | Meaning |
|---|---|
| `HashMismatch` | the event's content no longer matches its stored hash (edited) |
| `PreviousHashMismatch` | the event does not point at its predecessor's hash (event edited *and* its hash recomputed, or reordered) |
| `SequenceGap` | an event is missing (deleted) |

**Independently:** `docs/examples/verify_custody_log.py` re-computes the hashes from the API output with the
Python standard library only:

```bash
curl -s -H "Authorization: Bearer $TOKEN" http://localhost:5000/api/evidence/<id>/custody | python3 docs/examples/verify_custody_log.py
```

## What protects the log

| Layer | Protection |
|---|---|
| Code | `CustodyEvent` has no public setters; `EvidenceDbContext` refuses to save a modified or deleted `CustodyEvent`; the only way in is `ICustodyLog.Record`, which stages a *draft* chained at save time |
| Database | `BEFORE UPDATE OR DELETE` row trigger and `BEFORE TRUNCATE` statement trigger raise `integrity_constraint_violation` for every role |
| Hash chain | any edit, deletion or reordering is detected by `/api/custody/verify` |
| Blockchain (phase 4) | Merkle roots of the event hashes are anchored on a public chain |

Honest limits:

- Whoever owns the table (or a superuser) can switch the triggers off. They cannot do it unnoticed: the chain
  stops verifying. `CustodyTamperingTests` plays exactly this attack against a real PostgreSQL.
- A bare hash chain cannot detect an attacker who **rewrites the whole tail** and recomputes every hash, or who
  truncates the most recent events: the result is self-consistent. Only the external anchor (phase 4) closes that gap.
  `Rewriting_the_whole_tail_is_only_stopped_by_an_external_anchor` documents it as a test.
- EF Core's automatic retry strategy is disabled for this context: the append runs in a user transaction and an
  already chained event must not be replayed.
