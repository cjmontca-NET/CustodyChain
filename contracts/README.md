# contracts — `EvidenceAnchor`

Solidity 0.8.28 · Foundry · OpenZeppelin Contracts 5.7.0 (`AccessControl`, `MerkleProof`).

The contract stores **only** the Merkle root of each batch of custody events plus its sequence range. No
personal data and no evidence content ever reach the chain.

| Function | Who | What |
|---|---|---|
| `anchor(batchId, merkleRoot, fromSeq, toSeq)` | `ANCHORER_ROLE` | Stores a root, emits `RootAnchored` |
| `getRoot(batchId)` | anyone | `(root, fromSeq, toSeq, timestamp)`; reverts `BatchNotFound` |
| `verify(batchId, leaf, proof)` | anyone | OpenZeppelin sorted-pair Merkle proof against the anchored root |
| `leafOf(eventHash)` | anyone | `keccak256(bytes.concat(keccak256(abi.encode(eventHash))))` |

Invariants enforced on `anchor`: non-zero root, `1 ≤ fromSeq ≤ toSeq`, `batchId` strictly greater than the last one,
`fromSeq` greater than the previous batch's `toSeq`. Consequently a root can never be overwritten. Batch ids and
ranges may skip numbers (a failed batch does not block the next one).

Storage is two slots per batch: the root, and `fromSeq`/`toSeq`/`timestamp` packed (3 × `uint64`).

## Leaf convention (shared with the C# side)

`leaf = keccak256(bytes.concat(keccak256(abi.encode(eventHash))))`, where `eventHash` is the 32-byte SHA-256 of a
custody event. Internal nodes use sorted-pair hashing (as in OpenZeppelin `MerkleProof`); an odd node is promoted
unchanged. Golden vector (used by the Solidity test and, in phase 4, by the C# tests):

```
eventHash 0x00…01  →  leaf 0xb5d9d894133a730aa651ef62d26b0ffa846233c74177a591a4a896adfda97d22
```

## Bytecode for the .NET worker

`./export-bytecode.sh` writes the creation bytecode to `src/Evidence.Infrastructure/Blockchain/EvidenceAnchor.bytecode`
(embedded in the worker so it can deploy the contract). Run it whenever `src/EvidenceAnchor.sol` changes; CI fails if the
committed file is stale.

## Commands

```bash
git submodule update --init --recursive   # OpenZeppelin + forge-std
cd contracts
forge build
forge test                                 # unit + fuzz (1000 runs)
forge coverage --report summary            # EvidenceAnchor.sol: 100 %
forge fmt --check
```

## Deploy

Local Anvil (well-known public dev key; worthless outside Anvil):

```bash
anvil &
forge script script/Deploy.s.sol --rpc-url http://127.0.0.1:8545 --broadcast \
  --private-key 0xac0974bec39a17e36ba4a6b4d238ff944bacb478cbed5efcae784d7bf4f2ff80
```

Optional `ADMIN` / `ANCHORER` environment variables choose who gets each role (default: the deployer). For a public
testnet use a keystore (`--account`) and an RPC URL kept in your environment (step by step, incl. source verification on Arbiscan: [../docs/testnet.md](../docs/testnet.md)) — **never commit keys or RPC URLs with
API keys**.
