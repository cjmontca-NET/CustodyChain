# Anchoring and verification (phase 4)

The hash chain of [docs/custody-log.md](custody-log.md) proves that nobody *edited* the middle of the log, but it
cannot prove that the whole tail was not rewritten or the latest events removed. Anchoring closes that gap: the
Merkle root of every batch of events is written to a public chain, where the operator cannot change it.

```mermaid
flowchart LR
    api[Evidence API] -->|events, same tx| db[(PostgreSQL)]
    worker[Anchoring.Worker] -->|1. cut batch: range + Merkle root, Pending| db
    worker -->|2. anchor tx| chain[(EvidenceAnchor on Anvil / Arbitrum Sepolia)]
    worker -->|3. wait confirmations: Confirmed| db
    verifier([Anyone]) -->|GET /api/verify/...| api
    api -->|getRoot| chain
```

## What is written on-chain

Only `batchId`, the Merkle root, and the sequence range `fromSeq..toSeq` (contract: [contracts/README.md](../contracts/README.md)).
No personal data, no filenames, no evidence content. Leaves are SHA-256 event hashes, already opaque.

## Merkle tree (`Evidence.Domain/MerkleTree.cs`)

Byte-compatible with OpenZeppelin `MerkleProof` and therefore with `EvidenceAnchor.verify`:

| | |
|---|---|
| leaf | `keccak256(keccak256(abi.encode(eventHash)))` — `eventHash` is the 32-byte SHA-256 of the event; hashed twice so an internal node can never be read as a leaf |
| parent | `keccak256(min(a,b) ‖ max(a,b))` (sorted pair, compared as big-endian numbers) |
| odd node | promoted unchanged to the next level |
| proof | sibling hashes from leaf to root; empty for a one-leaf tree |

`Keccak256` is implemented in the domain (.NET only ships NIST SHA-3, which pads differently) and tested against
published vectors, `cast keccak` for block-boundary lengths, and the golden leaf shared with the Solidity tests
(`0x…01 → 0xb5d9…7d22`). The end-to-end tests build trees of several sizes in C# and have the **deployed contract**
accept every proof.

## Batching (outbox)

Events are immutable, so "anchored" is not a flag on them: it is the sequence range of a batch in `anchor_batches`.

1. Under an advisory lock, the worker takes the events after the last batch. It cuts a batch when **M events** are
   waiting (`Anchoring:MaxBatchEvents`) or the oldest one is **N minutes** old (`Anchoring:MaxBatchAge`).
2. The batch (`Id` = on-chain batch id, range, root, chain id, contract, status `Pending`) is stored in one transaction.
3. The anchor transaction is sent and its hash is **saved immediately** (`Submitted`).
4. After `Anchoring:RequiredConfirmations` blocks the batch becomes `Confirmed` with `TxHash` and `BlockNumber`.

### Restart safety

- Before sending, the worker asks the contract (`getRoot`). If the root is already there (it crashed after the node
  accepted the transaction) it finds the transaction in the `RootAnchored` log and carries on: **never sent twice**.
- A different root already on-chain for the id is never overwritten: the batch stays `Failed` with the reason.
- A reverted or lost transaction (unknown to the node for `TransactionLostAfter`) is retried. A batch is never
  skipped: ids must increase on-chain, so a failed batch stops the pass and later batches wait.
- Read calls to the node retry with exponential backoff and jitter (`Microsoft.Extensions.Resilience`); the loop
  itself backs off when passes fail. The anchor transaction is not retried blindly.

Metrics (meter `CustodyChain.Anchoring`): `batches_anchored`, `batches_failed`, `pending_events`, `last_anchor_age`
(seconds), `gas_used`.

## Verification

| Endpoint | |
|---|---|
| `GET /api/verify/evidence/{id}` | Full report for an item |
| `POST /api/verify/file` | `multipart/form-data` upload, hashed while streaming and never stored → is it registered, and is each match verified? |

For every item the API **trusts nothing it stored**:

1. **File:** re-hashes the blob from storage and compares with the registered SHA-256.
2. **Chain:** recomputes the hash chain from the item's first event to the tip.
3. **Anchors:** for each event in a `Confirmed` batch, rebuilds the Merkle tree from hashes *recomputed from the
   stored event fields* (not the stored `Hash` column), reads the root **from the contract**, and checks that the
   rebuilt root equals it and that the event's proof verifies.

Result: `Verified`, `Tampered` (the report says what and where) or `NotYetAnchored` (nothing is wrong, some events
are not confirmed yet). The report includes, per event, the proof, batch id, chain id, contract, transaction and
block, so a third party can repeat step 3 alone with `cast call <contract> "verify(uint256,bytes32,bytes32[])"`.

What each attack looks like:

| Attack | Caught by |
|---|---|
| Edit/delete a middle event | hash chain (and Merkle root) |
| Edit an event and recompute every later hash | **Merkle root on-chain** (the chain is self-consistent again) |
| Delete the latest events | **Merkle root on-chain** (the batch no longer has its events) |
| Replace the stored file | file hash |
| Operator rewrites a batch root | impossible: the contract refuses to overwrite it |

Limits, honestly: events newer than the last confirmed batch are only protected by the hash chain until they are
anchored (`NotYetAnchored`); and `Verified` is only as strong as the chain the contract lives on (a local Anvil proves
the mechanics, Arbitrum Sepolia gives public, independent evidence: see [testnet.md](testnet.md)). If the node is unreachable the API
answers `503`, never a false `Verified`; items with nothing anchored do not need the node at all.

## Configuration

| Key | Used by | |
|---|---|---|
| `Blockchain:RpcUrl` | API, worker | JSON-RPC endpoint |
| `Blockchain:ContractAddress` | API, worker | Optional. Else the address in `anchor_deployments` (written when the worker deploys) |
| `Blockchain:PrivateKey` | worker only | `ANCHORER_ROLE` key. **Never commit** (user secrets / environment). AppHost passes Anvil's public dev key |
| `Blockchain:DeployIfMissing` | worker | Deploy `EvidenceAnchor` when none exists (development) |
| `Anchoring:MaxBatchEvents`, `MaxBatchAge`, `RequiredConfirmations`, `PollInterval`, `TransactionLostAfter` | worker | See `AnchoringOptions` |

The contract bytecode is embedded from `contracts/` (`contracts/export-bytecode.sh` → `EvidenceAnchor.bytecode`);
CI re-exports it and fails if the committed file is stale.

On a chain with a public explorer (Arbitrum One/Sepolia) each proof also carries `contractUrl` and `transactionUrl`; they are `null`
on Anvil. Running against a public network: [testnet.md](testnet.md).

Local Anvil keeps its state in a Docker volume so deployed contracts survive restarts together with PostgreSQL. If you
wipe one volume, wipe the other (otherwise the database points to a chain that no longer has its batches and
verification correctly reports them as missing).
