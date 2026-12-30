# CustodyChain

[![CI](https://github.com/cjmontca-NET/CustodyChain/actions/workflows/ci.yml/badge.svg)](https://github.com/cjmontca-NET/CustodyChain/actions/workflows/ci.yml)

Digital evidence management with a **verifiable chain of custody**: files linked to a case are stored
immutably, every action is recorded in a tamper-evident log, and the log's integrity is anchored on a public
blockchain so a third party can verify it without trusting the operator. Only hashes / Merkle roots ever go
on-chain — never personal data or evidence content.

> Portfolio project: enterprise .NET 10 + Aspire 17 + blockchain (Solidity/Foundry/Nethereum) + AI-assisted
> classification with a human always approving. Fictional, generic domain (a public inspection body).

## Status

Phases 1–9 of the plan are done in code ([roadmap](docs/roadmap.md)); the contract is **deployed on Arbitrum Sepolia**
(see [docs/testnet.md](docs/testnet.md)) and a real run there ended in `Verified` with working explorer links.
Nothing is hosted: the demo runs locally, and the contract below can be inspected by anyone.

| Network | Contract | Explorer |
|---|---|---|
| Arbitrum Sepolia (421614) | `0x1a0ecce72DA11045110B9d8DF2bcD57c107FC277` | [View on Arbiscan](https://sepolia.arbiscan.io/address/0x1a0ecce72DA11045110B9d8DF2bcD57c107FC277#code) (source verified) |

[docs/demo-script.md](docs/demo-script.md) walks through the whole flow, including breaking the log live.

## What it shows

| Area | What is in it |
|---|---|
| **Evidence** | Streaming upload hashed server-side (SHA-256), content-addressed blobs, HTTP Range, duplicate and sealed-case rules in the domain |
| **Custody log** | Hash-chained, append-only (code, DB triggers and chain verification), canonical JSON, an [independent Python verifier](docs/examples/verify_custody_log.py) |
| **Blockchain** | `EvidenceAnchor.sol` (Foundry, 100 % coverage), Merkle roots anchored by a worker, C# tree byte-compatible with OpenZeppelin, `Verified` / `Tampered` / `NotYetAnchored` with proofs and explorer links |
| **Security** | Keycloak, role policies, secure-by-default fallback, the actor in every event is the signed-in user |
| **AI** | Hybrid PII detection (validators + local LLM), guardrails, proposals approved by a Custodian, redaction into derived items |
| **Front-end** | Angular 22 (signals, standalone, lazy routes), PKCE login, upload progress, custody timeline, public verification page, proposals inbox |
| **Engineering** | Aspire 17 AppHost, Testcontainers against real PostgreSQL / Azurite / Anvil / Keycloak, 0 warnings, CI for .NET, Foundry and Angular |

## Why a blockchain?

A SHA-256 only proves a file matches a hash that somebody stored, and if that hash lives in the operator's own database,
the operator can change the file and recompute the whole custody log consistently. The hash chain catches partial edits;
the **Merkle root published on a public chain** catches a complete rewrite, because the operator cannot change what is
already on-chain. A stranger can then verify an item with a proof and the contract, without trusting us, and the block
gives a date nobody controls. Only 32-byte roots go on-chain, in batches.

It does not prove the evidence was true when captured, and it detects deletion instead of preventing it. Read the full
argument, its limits and the RFC 3161 alternative in [docs/why-blockchain.md](docs/why-blockchain.md).

## Documentation

| | |
|---|---|
| [Architecture](docs/architecture.md) | Components, flows, trust boundaries, what protects what |
| [Why a blockchain?](docs/why-blockchain.md) | What the anchor adds over a plain hash, and what it does not do |
| [Decisions (ADRs)](docs/adr/README.md) | Hash chain + Merkle anchoring · only roots on-chain · PostgreSQL + Blob · hybrid PII · Anvil / Arbitrum Sepolia |
| [Demo script](docs/demo-script.md) | A 30-minute interview walkthrough, including breaking the log live |
| [Custody log](docs/custody-log.md) · [Anchoring](docs/anchoring.md) · [Auth](docs/auth.md) · [AI analysis](docs/ai-analysis.md) · [Front-end](docs/frontend.md) · [Testnet](docs/testnet.md) | One document per area |
| [Roadmap](docs/roadmap.md) · [Phase notes](docs/phases.md) | The plan, what is open, what each phase delivered |

## Solution layout

| Project | Responsibility |
|---|---|
| `contracts/` | Foundry project: `EvidenceAnchor.sol`, tests, deploy script |
| `src/CustodyChain.AppHost` | Aspire 17 orchestration: PostgreSQL, Azurite, Anvil, Evidence API, Anchoring Worker |
| `src/Anchoring.Worker` | `BackgroundService`: batches custody events, anchors Merkle roots, confirms |
| `src/CustodyChain.ServiceDefaults` | OpenTelemetry, health checks (`/health`, `/alive`), resilience, service discovery |
| `src/Evidence.Domain` | `CaseFile` aggregate, `EvidenceItem`, `CustodyEvent` + `ChainVerifier` (hash chain), `MerkleTree`, `AnchorBatch`, Keccak-256 — pure C# |
| `src/Evidence.Application` | Use cases and ports (`IEvidenceStorage`, `ICaseFileRepository`, `ICustodyLog`), `HashingReadStream` |
| `src/Evidence.Infrastructure` | EF Core (PostgreSQL) + migrations (incl. append-only triggers), custody log, outbox, Azure Blob adapter, Nethereum adapter (`IAnchorRegistry`) |
| `web/` | Angular 22 app: login, case files, upload, custody timeline, public verification, proposals inbox |
| `src/Evidence.Api` | Minimal APIs, ProblemDetails mapping, OpenAPI/Scalar |
| `tests/Evidence.Domain.Tests` | Domain + application unit tests (fakes, no containers) |
| `tests/Evidence.Api.IntegrationTests` | Real API against PostgreSQL + Azurite + Anvil via Testcontainers |

## Run it

Requirements: .NET SDK 10, Docker, Node.js 22+ (for the front-end).

```bash
dotnet run --project src/CustodyChain.AppHost
```

The first run pulls the Anvil and Keycloak images and downloads the language model (`qwen3:4b-instruct`, about 2.5 GB), so some
resources stay in *Waiting* for a few minutes; the worker deploys the contract and anchors batches every few seconds in
Development (`Anchoring:MaxBatchAge`). Open the Aspire dashboard (URL printed in the console), find the `evidence-api` endpoint and browse to
`/scalar/v1` for the API reference, or use [`requests.http`](requests.http). The Angular app is the `web` resource on <http://localhost:4200> (the AppHost runs `npm install` and `ng serve`). Keycloak listens on port 8080; sign in
as `investigator`, `custodian` or `auditor` (password `demo`, development realm only).

```bash
dotnet build          # 0 warnings (TreatWarningsAsErrors)
dotnet test           # unit + integration (needs Docker)
(cd web && npm ci && npm test && npm run build)   # front-end
(cd contracts && forge test)   # smart contract; needs `git submodule update --init --recursive`
```

## API

| Method | Route | Role | Notes |
|---|---|---|---|
| POST | `/api/case-files` | Investigator | Create a case file (`{ "title": "..." }`) → reference like `CF-2026-000001` |
| GET | `/api/case-files` | any role | Newest case files (`?limit=`, max 200) as list rows with item counts |
| GET | `/api/case-files/{id}` | any role | Metadata + evidence items |
| POST | `/api/case-files/{id}/evidence` | Investigator | `multipart/form-data`, first file part is streamed and hashed; optional `X-Content-Sha256` header. Logs `Registered` |
| POST | `/api/case-files/{id}/seal` | Custodian | Seals the case file. Logs a case-level `Sealed` event |
| GET | `/api/evidence/{id}` | any role | Item metadata (never logged) |
| GET | `/api/evidence/{id}/content` | Investigator, Custodian | Streams the file with Range support. Logs `Downloaded`; `?preview=true` serves inline and logs `Viewed` |
| POST | `/api/evidence/{id}/transfer` | Custodian | `{ "newCustodian": "..." }`. Logs `Transferred` |
| GET | `/api/evidence/{id}/custody` | any role | Ordered custody log of the item (plus case-level events) |
| POST | `/api/evidence/{id}/analysis` | Investigator | AI analysis: stores pending proposals (classification, redaction). Logs `Viewed` and `RedactionProposed` |
| GET | `/api/evidence/{id}/proposals` | any role | The item's proposals and their status |
| POST | `/api/evidence/{id}/proposals/{pid}/approve` | Custodian | Applies a proposal. Logs `Classified` or `RedactionApproved` (+ `Registered` for the redacted copy) |
| GET | `/api/proposals/pending` | any role | The approver's inbox: pending proposals with their file and case file |
| GET | `/api/verify/evidence/{id}` | anonymous (configurable) | Full report: file hash, hash chain, Merkle proofs against the on-chain roots → `Verified` / `Tampered` / `NotYetAnchored` |
| POST | `/api/verify/file` | anonymous | Upload a file (hashed, never stored) → is it registered? verified? |
| GET | `/api/custody/verify` | any role | Re-computes the whole hash chain: `isValid`, `eventsChecked`, `firstInvalidSequence`, `reason` |

Every route needs a bearer token except the two verification routes (see [docs/auth.md](docs/auth.md)). The actor
recorded for each action is the token's `preferred_username`.

Try the independent verifier on a real log:

```bash
curl -s -H "Authorization: Bearer $TOKEN" http://localhost:5000/api/evidence/<id>/custody | python3 docs/examples/verify_custody_log.py
```

## Conventions

Code, comments, commits and docs in English. Central Package Management, `.slnx`, warnings as errors.
Specification and rules for AI coding assistants: [AGENTS.md](AGENTS.md).

## License

MIT
