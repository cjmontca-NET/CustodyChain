# 0005 — Anvil locally, Arbitrum Sepolia for the public demo

Status: accepted · Date: 2026-12-27

## Context

Development and tests need a chain that is instant, free and disposable. A demo that claims "verifiable without
trusting the operator" needs a chain the operator does not control. Those two needs are opposite, and the same code
must serve both.

## Decision

- **Locally and in CI**: an **Anvil** container in the AppHost (state kept in a volume), with the contract deployed
  automatically by the worker on first start and Anvil's well-known development key. Tests run on Anvil only.
- **Public demo**: **Arbitrum Sepolia** (chain id 421614). Cheap, fast blocks, free test ETH, a familiar explorer.
  The RPC URL and the anchorer's private key come from user secrets or environment variables and are **never
  committed**. The AppHost switches network when `Parameters:blockchain-rpc-url` is set ([testnet.md](../testnet.md)).
- One code path: `Blockchain:RpcUrl`, `Blockchain:ContractAddress`, `Blockchain:PrivateKey`. The chain id is read from
  the node, stored with every batch, and a batch is refused on a different chain.
- Two accounts on a public network: a cold **admin** and a hot **anchorer** that can only append roots. A leaked
  anchorer key can be revoked and cannot overwrite anything already anchored.

## Alternatives considered

| Option | Why not |
|---|---|
| Hardhat node | Anvil is part of Foundry, which already runs the contract tests and the deploy script. |
| Ethereum Sepolia | Works unchanged (add its explorer to `BlockExplorer`); Arbitrum is cheaper and matches the author's earlier work. |
| Mainnet | Costs real money and the contract is not audited; the demo does not need it. |
| Public chain in CI | Flaky, slow and needs secrets; the mechanics are identical on Anvil. |

## Consequences

- `Verified` on Anvil proves the mechanics, not independence: whoever runs the machine can reset the chain. Only the
  public deployment gives independent evidence, and the docs say so.
- Block explorer links are produced for known public chains (`BlockExplorer`) and are `null` on Anvil.
- Switching a database between chains is unsafe (old batches would not exist on the new chain); the runbook says to
  start from an empty volume.
- Confirmation depth defaults to 1; a rollup with one sequencer may justify a higher value.
