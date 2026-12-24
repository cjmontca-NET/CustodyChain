# Roadmap

One pull request per phase, in this order.

| # | Phase | Status |
|---|---|---|
| 1 | **Skeleton**: solution, AppHost (PostgreSQL, Azurite), ServiceDefaults, Evidence API with case files + streaming upload + hash + blob storage, domain tests, CI | ✅ Done |
| 2 | **Custody log**: hash-chained `CustodyEvent`, append-only enforcement, `/custody` endpoint, chain verification + tampering test | ⏳ Next |
| 3 | **Smart contract**: Foundry project, `EvidenceAnchor.sol` + full tests, deploy script, CI job for `forge test` | ⬜ |
| 4 | **Anchoring**: Anvil in AppHost, auto deploy, C# Merkle tree compatible with OpenZeppelin, worker, verification endpoint, E2E on Anvil | ⬜ |
| 5 | **Auth**: Keycloak realm, roles, policies, demo users | ⬜ |
| 6 | **AI analysis**: Analysis API, agent, regex validators, proposals + approval, derived redacted items | ⬜ |
| 7 | **Angular front-end**: login, case list, upload with progress, custody timeline, public verification page, proposals inbox | ⬜ |
| 8 | **Public testnet**: Arbitrum Sepolia config, contract address in README, block explorer link | ⬜ |
| 9 | **Polish**: README with GIF, architecture doc, ADRs, interview demo script | ⬜ |

## Deferred from phase 1 (not yet in the API table)

- `GET /api/evidence/{id}` (item metadata) and `GET /api/evidence/{id}/content` (streaming download with Range)
  — the latter needs the `Downloaded` custody event, so it lands with phase 2.
- `POST /api/case-files/{id}/seal` — the domain rule exists and is tested; the endpoint needs the `Custodian`
  role (phase 5) and a `Sealed` custody event (phase 2).
