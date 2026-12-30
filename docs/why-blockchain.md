# Why a blockchain?

The fair question: *every file already has a SHA-256, so what does a blockchain add?* This page answers it, including
what it does **not** do.

## What a hash alone proves

A SHA-256 proves that a file matches a hash **that somebody stored**. If that hash lives in the operator's own database,
the operator (or an administrator, or an attacker with database access) can change the file, recompute its hash and
recompute every later link of the custody log. The result is perfectly self-consistent, and nothing inside the system can
tell it from the original.

The hash chain is still useful: it detects any *partial* edit, which is the common accident or the clumsy attack. What it
cannot detect is a **complete, consistent rewrite by whoever controls the data**.

## What the anchor adds

Every few minutes the worker publishes one **Merkle root** of the newest custody events on a public chain. From then on:

- **The operator cannot rewrite its past.** A root already on-chain cannot be changed or deleted, so a rewritten log no
  longer matches it. The tail-rewrite and truncation attacks are covered by end-to-end tests on Anvil.
- **A stranger can verify without trusting us.** Given an event, the system returns a Merkle proof; the verifier recomputes
  the root and compares it with the one read from the contract. The proof and the contract are public, and the
  verification page links both on the block explorer.
- **There is a date nobody controls.** The block timestamp shows the events existed **no later than** that block.

```mermaid
flowchart LR
    a[Operator rewrites file + hash + whole chain] --> b{Compare with the root on-chain}
    b -->|root differs| c[Tampered]
    b -->|root matches| d[Verified]
```

## Why only roots, and why in batches

- **Privacy**: only 32-byte roots go on-chain, never evidence or personal data, so the right to erasure is not in conflict
  with an immutable ledger ([ADR 0002](adr/0002-only-roots-on-chain.md)).
- **Cost**: one transaction per batch, not per event. A real batch on Arbitrum Sepolia cost about 0.0000026 ETH
  ([ADR 0001](adr/0001-hash-chained-log-with-merkle-anchoring.md)).

## What it does not do

Being honest about the limits is part of the design:

- It does **not** prove the evidence was true or authentic when it was captured, only that it has not changed since.
- It does **not** prevent deletion; it makes tampering **detectable**.
- Events newer than the last batch are `NotYetAnchored`: there is a window with no external witness.
- The operator can still refuse to anchor. The system reports that honestly instead of hiding it.

## The alternative worth naming

A **qualified timestamp (RFC 3161 / eIDAS)** from a trust service also gives a certain date, and in the EU it carries a
legal presumption that a public chain does not get automatically. The chain wins where **public, vendor-independent
verification** and low cost per batch matter. A production system could well do both; this project uses the chain because
that is the point of the exercise.

## See it

The deployed contract and a verified run are in the [testnet notes](testnet.md); the live tampering segment in the
[demo script](demo-script.md) shows the difference between the hash chain and the anchor.
