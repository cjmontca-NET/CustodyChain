# 0001 — Hash-chained custody log with periodic Merkle anchoring

Status: accepted · Date: 2026-12-27

## Context

The value of the system is that a third party can believe the custody log without trusting whoever runs it. An
ordinary audit table does not give that: the operator, or anyone with database access, can edit it.

Two properties are needed. **Tamper evidence**: changing or removing a past event must be detectable. **Independence**:
the proof must not depend on the operator's own infrastructure. A single database cannot provide the second.

## Decision

1. Every custody event carries `PreviousHash` and `Hash = SHA-256(canonical JSON, including PreviousHash)`. The log is
   one global chain with gapless sequence numbers ([custody-log.md](../custody-log.md)).
2. Every N minutes or M events, the hashes of the new events form a **Merkle tree** and only its **root** is written
   to a public chain, in one transaction per *batch* ([anchoring.md](../anchoring.md)).
3. Verification recomputes the file hash, the chain from the event onwards, and the Merkle proof, then compares the
   root with the one read from the contract.

The hash chain alone proves "nobody edited the middle". The on-chain root adds "nobody rewrote the tail with
recomputed hashes, and nobody deleted the latest events": the two attacks that a self-consistent chain cannot catch,
and that the end-to-end tests perform.

## Alternatives considered

| Option | Why not |
|---|---|
| One transaction per event | Cost and throughput scale with events, not batches; each event would also become individually visible on a public ledger. |
| Hash chain only | Operator can rewrite the tail and recompute every hash; nothing external contradicts it. |
| Trusted timestamping service (RFC 3161) | Valid, but the trust moves to one authority; a public chain removes it, and it is the point of the portfolio. |
| One chain per case file | Anchoring would need a root per case file, multiplying transactions. A single chain batches by sequence range. |

## Consequences

- Cost is per batch, not per event, and tunable (`Anchoring:MaxBatchEvents`, `MaxBatchAge`).
- Events newer than the last confirmed batch are protected only by the hash chain until the next anchor. The API says
  so honestly with `NotYetAnchored` instead of pretending.
- Custody writes are serialised (advisory lock) so the chain cannot fork. Fine for case management; it would not suit
  a high-throughput ledger.
- The Merkle tree must be byte-compatible between C# and Solidity (OpenZeppelin double-hash leaves, sorted pairs). This
  is covered by golden vectors and by tests where the deployed contract accepts proofs built in C#.
