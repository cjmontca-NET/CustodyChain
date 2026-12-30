# Roadmap

One pull request per phase, in this order.

| # | Phase | Status |
|---|---|---|
| 1 | **Skeleton**: solution, AppHost (PostgreSQL, Azurite), ServiceDefaults, Evidence API with case files + streaming upload + hash + blob storage, domain tests, CI | ✅ Done |
| 2 | **Custody log**: hash-chained `CustodyEvent`, append-only enforcement, `/custody` endpoint, chain verification + tampering test | ✅ Done |
| 3 | **Smart contract**: Foundry project, `EvidenceAnchor.sol` + full tests, deploy script, CI job for `forge test` | ✅ Done |
| 4 | **Anchoring**: Anvil in AppHost, auto deploy, C# Merkle tree compatible with OpenZeppelin, worker, verification endpoint, E2E on Anvil | ✅ Done |
| 5 | **Auth**: Keycloak realm, roles, policies, demo users | ✅ Done |
| 6 | **AI analysis**: Analysis API, agent, regex validators, proposals + approval, derived redacted items | ✅ Done |
| 7 | **Angular front-end**: login, case list, upload with progress, custody timeline, public verification page, proposals inbox | ✅ Done |
| 8 | **Public testnet**: Arbitrum Sepolia config, contract address in README, block explorer link | ✅ Contract deployed on Arbitrum Sepolia and verified end to end (see the testnet notes below) |
| 9 | **Polish**: README, architecture doc, ADRs, interview demo script | ✅ Done. The demo GIF was dropped on purpose: nothing is hosted, and the deployed contract on Arbiscan is the verifiable demo |

## Delivered in phase 2 beyond the original bullet

The endpoints deferred from phase 1 landed here because they produce custody events: `GET /api/evidence/{id}`,
`GET /api/evidence/{id}/content` (Range), `POST /api/evidence/{id}/transfer` and `POST /api/case-files/{id}/seal`.

## Delivered in phase 3 beyond the original bullet

Two extra invariants in `anchor` (not in the spec's signature, no spec decision changed): `fromSeq` must be ≥ 1 and
≤ `toSeq`, and a batch must start after the previous batch's `toSeq`, so anchored ranges never overlap. Plus a pure
helper `leafOf(eventHash)` so C# and Solidity can be checked against the same golden vector.

## Delivered in phase 4 beyond the original bullet

- `GET /api/verify/evidence/{id}` and `POST /api/verify/file` (planned for phase 4 in the spec's API table).
- Contract deployment by the worker itself (`Blockchain:DeployIfMissing`, address kept in `anchor_deployments`)
  instead of a separate deploy step, so the same code path works for Anvil and a public testnet.
- Contract bytecode embedded from `contracts/` with a CI drift check; `bytecode_hash = "none"` in `foundry.toml`
  makes the build reproducible.

## Delivered in phase 5 beyond the original bullet

- `Verification:AllowAnonymous` switch for the "Auditor / anonymous (configurable)" row of the API table.
- Secure-by-default fallback policy, bearer scheme in the OpenAPI document (usable from Scalar) and ProblemDetails
  for 401/403.
- A second realm client for scripts and tests (password grant, development only); tests use real Keycloak tokens.

## Delivered in phase 6 beyond the original bullet

- Graceful degradation: when the model is down the validators' findings still become a redaction proposal
  (`ModelUsed=false`, no classification proposal).
- Concurrency-safe approval (a proposal is decided once, even with parallel requests) and an "outdated proposal"
  check: the redaction offsets are pinned to the hash of the extracted text.
- A new analysis supersedes the pending proposals of the item (`Superseded` status).

## Delivered in phase 9

- [architecture.md](architecture.md), five ADRs in [adr/](adr/README.md) and the [demo script](demo-script.md) (with a live
  tampering segment). The README is now a thematic overview; the per-phase notes moved to [phases.md](phases.md).
- Contract deployed on Arbitrum Sepolia (see below). The demo GIF was dropped (decision by the owner): nothing is
  hosted, since open uploads would need moderation and a funded hot wallet.

## Found by running the whole AppHost for the first time

Until then each service had been tested on its own (Testcontainers, hand-started processes). Starting the AppHost end to
end exposed three wiring bugs, all fixed:

- Keycloak was served over HTTPS (Aspire 17 dev certificate), so `http://localhost:8080` answered an empty reply.
- `evidence-api` and `analysis-api` declared no endpoint: both bound Kestrel's default port 5000 and collided, and the
  Evidence API never got the Analysis API's address. Each now declares `WithHttpEndpoint(env: "ASPNETCORE_HTTP_PORTS")`.
- The front-end's dev proxy read `services__evidence-api__http__0`, a name `sh -c` drops (hyphens). It now reads
  `EVIDENCE_API_HTTP` first.

Verified afterwards on that AppHost: upload, AI analysis (local model, about 45 s on CPU), approval by a Custodian, all 5
events anchored on Anvil and `Verified`, and the live tampering segment of the demo script (trigger off, edit → `Tampered`).

## Delivered in phase 8

- AppHost can target a public network (`Parameters:blockchain-rpc-url` / `blockchain-private-key` /
  `blockchain-contract-address`, kept in user secrets); without them it starts Anvil as before.
- `BlockExplorer` (pure, tested) turns chain id + address/tx into Arbiscan links; verification proofs carry
  `contractUrl` / `transactionUrl` and the verify page shows "View on explorer".
- Runbook with two accounts (cold admin, hot anchorer) and source verification on Arbiscan: [testnet.md](testnet.md).

## Delivered in phase 7 beyond the original bullet

- `GET /api/case-files` and `GET /api/proposals/pending`: the spec's API table had no way to list case files or to
  find proposals across items, and the front-end needs both. Both are read-only and open to any signed-in role.
- A CI job for the front-end (unit tests and production build).
- The dev server proxies `/api`, so no CORS policy exists to misconfigure.

## Still open

- Approval is all-or-nothing per proposal: a Custodian cannot drop individual findings, and there is no explicit
  "reject" (a rejected proposal stays pending until a new analysis supersedes it). The inbox shows this honestly: it
  only offers Approve. Needs an API change (a `Rejected` status and event), so it is left as a decision.
- The front-end has unit tests for its logic and two pages, and was smoke-tested by hand in a browser against the real
  API and Keycloak, but there is no automated end-to-end suite yet.
- The UI is English only and has no dark theme.
- No OCR: scanned PDFs and images yield no text, so they are reported as not analysable (422). Images would need the
  optional vision model.
- The Analysis API is internal and unauthenticated (it only ever sees extracted text, from the Evidence API, inside
  the AppHost network). Service-to-service auth would be needed before exposing it.
- The custody log stores the username, not the immutable Keycloak `sub`; renaming a user in Keycloak would not
  rewrite history, but two different people could in theory reuse a freed username. Revisit if users become mutable.
- The worker has no identity of its own (it has no HTTP surface); service-to-service auth is out of scope.
- Verification itself is not logged as a custody event (the spec only lists viewing/downloading).
- Deployed on Arbitrum Sepolia at `0x1a0ecce72DA11045110B9d8DF2bcD57c107FC277` (admin = cold deployer, `ANCHORER_ROLE` = a separate hot account; both roles
  checked on-chain). **End to end confirmed**: upload -> batch 3 anchored in tx `0x6830b9b9…979860` (block 342481424) ->
  the public verify page shows `Verified` with a leaf, computed root and on-chain root that match, and working explorer
  links. **Where we left off**: nothing is pending. Optional: verify the source on Arbiscan (needs `ETHERSCAN_API_KEY`).
