# Roadmap

One pull request per phase, in this order.

| # | Phase | Status |
|---|---|---|
| 1 | **Skeleton**: solution, AppHost (PostgreSQL, Azurite), ServiceDefaults, Evidence API with case files + streaming upload + hash + blob storage, domain tests, CI | ✅ Done |
| 2 | **Custody log**: hash-chained `CustodyEvent`, append-only enforcement, `/custody` endpoint, chain verification + tampering test | ✅ Done |
| 3 | **Smart contract**: Foundry project, `EvidenceAnchor.sol` + full tests, deploy script, CI job for `forge test` | ✅ Done |
| 4 | **Anchoring**: Anvil in AppHost, auto deploy, C# Merkle tree compatible with OpenZeppelin, worker, verification endpoint, E2E on Anvil | ⏳ Next |
| 5 | **Auth**: Keycloak realm, roles, policies, demo users | ⬜ |
| 6 | **AI analysis**: Analysis API, agent, regex validators, proposals + approval, derived redacted items | ⬜ |
| 7 | **Angular front-end**: login, case list, upload with progress, custody timeline, public verification page, proposals inbox | ⬜ |
| 8 | **Public testnet**: Arbitrum Sepolia config, contract address in README, block explorer link | ⬜ |
| 9 | **Polish**: README with GIF, architecture doc, ADRs, interview demo script | ⬜ |

## Delivered in phase 2 beyond the original bullet

The endpoints deferred from phase 1 landed here because they produce custody events: `GET /api/evidence/{id}`,
`GET /api/evidence/{id}/content` (Range), `POST /api/evidence/{id}/transfer` and `POST /api/case-files/{id}/seal`.

## Delivered in phase 3 beyond the original bullet

Two extra invariants in `anchor` (not in the spec's signature, no spec decision changed): `fromSeq` must be ≥ 1 and
≤ `toSeq`, and a batch must start after the previous batch's `toSeq`, so anchored ranges never overlap. Plus a pure
helper `leafOf(eventHash)` so C# and Solidity can be checked against the same golden vector.

## Still open

- Role enforcement (`Custodian` for transfer/seal, `Investigator`/`Custodian` for content, `Auditor` read-only)
  and the real actor identity — phase 5. Until then the actor is `anonymous` and all endpoints are open.
- `GET /api/verify/evidence/{id}` / `POST /api/verify/file` (file hash + chain + Merkle proof + on-chain root) — phase 4.
  `GET /api/custody/verify` is the chain-only building block it will reuse.
