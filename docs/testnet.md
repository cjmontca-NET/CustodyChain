# Public testnet (Arbitrum Sepolia)

Locally the custody log is anchored on Anvil, which proves the mechanics but not much else: whoever runs the machine
can reset the chain. On a **public network** nobody, including the operator, can change an anchored root, so
`Verified` becomes evidence a third party can check on their own. Arbitrum Sepolia is the demo network: gas costs
nothing, blocks take a fraction of a second and the explorer is the familiar Etherscan UI.

| | |
|---|---|
| Network | Arbitrum Sepolia (chain id `421614`) |
| Explorer | <https://sepolia.arbiscan.io> |
| Public RPC | `https://sepolia-rollup.arbitrum.io/rpc` (rate limited; a provider URL is steadier) |
| Contract address | [`0x1a0ecce72DA11045110B9d8DF2bcD57c107FC277`](https://sepolia.arbiscan.io/address/0x1a0ecce72DA11045110B9d8DF2bcD57c107FC277) |

Only 32-byte Merkle roots and sequence ranges are written. No personal data, file name or evidence content ever reaches
the chain (see `docs/anchoring.md`).

## Keys: two accounts, neither in the repo

| Account | Holds | Why separate |
|---|---|---|
| **Deployer / admin** | `DEFAULT_ADMIN_ROLE` | Cold: only used to deploy and to grant or revoke the anchorer. |
| **Anchorer** | `ANCHORER_ROLE` | Hot: its key sits in the worker's environment and can only append roots. If it leaks, the admin revokes it; nobody can overwrite or delete what is already anchored. |

Both need a little test ETH from an Arbitrum Sepolia faucet (the anchorer needs far less: one transaction per batch).

## 1. Deploy the contract

```bash
# once: store the deployer key encrypted in Foundry's keystore (prompts for the key and a password)
cast wallet import custodychain-deployer --interactive
cast wallet new                      # a fresh anchorer key; note the address, keep the private key for step 2

export RPC=https://sepolia-rollup.arbitrum.io/rpc
export ANCHORER=0x...                # the anchorer ADDRESS (not its key)
export ETHERSCAN_API_KEY=...         # optional: only to verify the source on Arbiscan

cd contracts
forge script script/Deploy.s.sol --rpc-url "$RPC" --account custodychain-deployer --broadcast \
  --verify --verifier etherscan --chain arbitrum-sepolia
```

`ADMIN` is not set, so the deployer is admin; `ANCHORER` gets `ANCHORER_ROLE`. The script prints
`EvidenceAnchor deployed at 0x…`. Verifying the source on Arbiscan (`--verify`) lets anyone read the code next to the
address, which is the point of a public demo. It can also be done afterwards (this is what was run):

```bash
cd contracts
forge verify-contract <contract> src/EvidenceAnchor.sol:EvidenceAnchor --chain-id 421614 \
  --constructor-args $(cast abi-encode "constructor(address,address)" <admin> <anchorer>) --watch
```

Check the result:

```bash
cast call <contract> "hasRole(bytes32,address)(bool)" $(cast keccak ANCHORER_ROLE) $ANCHORER --rpc-url "$RPC"   # true
```

## 2. Point the AppHost at it

The AppHost starts Anvil unless `Parameters:blockchain-rpc-url` is defined; then it skips Anvil and uses your network.
Values live in user secrets (the RPC URL can carry an API key, so it is a secret too):

```bash
dotnet user-secrets set --project src/CustodyChain.AppHost "Parameters:blockchain-rpc-url" "$RPC"
read -rs -p "Anchorer private key: " K && echo   # typed silently, kept out of the shell history
dotnet user-secrets set --project src/CustodyChain.AppHost "Parameters:blockchain-private-key" "$K"; unset K
dotnet user-secrets set --project src/CustodyChain.AppHost "Parameters:blockchain-contract-address" "0x<contract>"
dotnet run --project src/CustodyChain.AppHost
```

- Without `blockchain-contract-address` the worker deploys its own `EvidenceAnchor` on first start (it then is admin
  and anchorer, which is fine for a quick try, not for the shared demo).
- The worker refuses to anchor on a chain other than the one a batch was created for, so do not reuse a database that
  already holds batches of another network: start from an empty PostgreSQL data volume.
- Outside Aspire the same values are plain configuration: `Blockchain__RpcUrl`, `Blockchain__PrivateKey` (worker only),
  `Blockchain__ContractAddress`.

## 3. See it work

1. Upload something and wait for the next batch (`Anchoring:MaxBatchAge`, a few minutes by default).
2. Open `/verify/<id>` in the web app. The proof of each anchored event has **View on explorer ↗** links to the
   contract and to the transaction; the `RootAnchored` event of that transaction carries the same Merkle root the page
   shows as *Root on-chain*.
3. `GET /api/verify/evidence/{id}` returns the same links as `contractUrl` / `transactionUrl` (they are `null` on chains
   without a known explorer, such as Anvil).

## Deployed contract

| Network | Contract | Deployment tx |
|---|---|---|
| Arbitrum Sepolia (421614) | [`0x1a0ecce72DA11045110B9d8DF2bcD57c107FC277`](https://sepolia.arbiscan.io/address/0x1a0ecce72DA11045110B9d8DF2bcD57c107FC277) | [`0x549bf18c…`](https://sepolia.arbiscan.io/tx/0x549bf18cd4e2c99f767366318b8754a0f4cb646a1f50c63b9fb709df6eb724a0) |

Deployed at block 342289057. The admin (`DEFAULT_ADMIN_ROLE`) is a cold deployer account; a separate hot account holds
only `ANCHORER_ROLE`. Both roles were checked on-chain after the deployment. The source is **verified on Arbiscan**, so anyone can read the
contract at [`#code`](https://sepolia.arbiscan.io/address/0x1a0ecce72DA11045110B9d8DF2bcD57c107FC277#code).

## Not covered

- Mainnet (`42161`) links exist but nothing is deployed there; the contract has not been audited.
- Reorg depth: `Anchoring:RequiredConfirmations` defaults to 1. Arbitrum Sepolia is a rollup with a single sequencer,
  so raise it if you want to wait for more blocks.
- The CI never talks to a public network: tests run on Anvil only.

## Troubleshooting

- **The worker logs `Anchoring pass failed` every minute** and never sends a transaction: open the exception in the Aspire
  dashboard. `FormatException ... not hex` means the `blockchain-private-key` secret holds something that is not a key
  (for example a copied placeholder). Re-set it as above; `user-secrets list` should show a value of 66 characters.
- **Old data after switching networks**: the PostgreSQL volume survives between runs, so batches anchored on Anvil stay in
  the database and will not verify against the public contract. Use a new case file, or reset the volume for a clean demo.
