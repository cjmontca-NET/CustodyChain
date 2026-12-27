# Architecture decision records

Short records of the decisions that shaped CustodyChain: what was decided, why, what else was considered and what it
costs. Format: context → decision → alternatives → consequences. A record is never edited to hide a change of mind;
a later one supersedes it.

| # | Decision | Status |
|---|---|---|
| [0001](0001-hash-chained-log-with-merkle-anchoring.md) | Hash-chained custody log with periodic Merkle anchoring (not one transaction per event) | Accepted |
| [0002](0002-only-roots-on-chain.md) | Only Merkle roots on-chain, never personal data | Accepted |
| [0003](0003-postgresql-and-blob-storage.md) | PostgreSQL + Blob Storage (not Cosmos DB) | Accepted |
| [0004](0004-hybrid-pii-detection-with-human-approval.md) | Hybrid PII detection (validators + LLM) with human approval | Accepted |
| [0005](0005-anvil-locally-arbitrum-sepolia-publicly.md) | Anvil locally, Arbitrum Sepolia for the public demo | Accepted |
