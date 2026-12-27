# 0002 — Only Merkle roots on-chain, never personal data

Status: accepted · Date: 2026-12-27

## Context

Evidence files and custody events can contain personal data (names, identity numbers, addresses, e-mails). A public
blockchain is permanent and readable by everyone. GDPR gives people the right to erasure and requires data
minimisation; data written to a public chain cannot be deleted.

## Decision

The contract stores **only**: the batch id, a 32-byte Merkle root, the sequence range `fromSeq..toSeq` and a timestamp.
Nothing else is ever sent: no file name, no evidence content, no actor, no case reference, no event details.

The leaves of the tree are SHA-256 hashes of canonical events, and are then hashed again (`keccak256` of a
`keccak256`), so what the chain holds is opaque. A root cannot be reversed to events, and a single event cannot be
guessed from it without already holding that event.

## Alternatives considered

| Option | Why not |
|---|---|
| Put per-event hashes on-chain | Still opaque, but needlessly granular and costly (see ADR 0001); the root is enough to prove any event. |
| Store a hash of the file on-chain | A file hash is the identifier of a known file: anyone holding the same file can confirm it is registered. Kept off-chain; `POST /api/verify/file` is the controlled way to ask. |
| Permissioned chain / private ledger | Removes the independence that makes the proof valuable. |

## Consequences

- Right to erasure stays possible in the off-chain stores. Deleting or redacting data does not touch the chain; the
  custody events themselves are append-only by design, so erasure of personal data is handled by *derived redacted
  copies* (ADR 0004) and by not putting personal data into event details: `RedactionProposed` records counts per
  type, never the text.
- Verification needs the operator's database to supply the events behind a proof. The chain proves integrity, not
  availability: if the operator deletes events, verification reports `Tampered`, it cannot restore them.
- Anyone can see *that* anchoring happened, when, and how many events a batch covers. That metadata is accepted.
