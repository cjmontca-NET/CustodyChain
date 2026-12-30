# AGENTS.md — CustodyChain

Context and specification for AI coding assistants (Claude Code, Copilot, Cursor…).
The repo starts empty: build it phase by phase following this document. Also read `SHARED-LESSONS.md`.

## 1. Purpose

CustodyChain is a **portfolio project** by a Senior .NET full-stack developer (13 years of .NET; microservices,
Dapr, Azure; also two blockchain master's degrees with Solidity/Foundry/Hardhat projects).

It is a **digital evidence management system with a verifiable chain of custody**:
files linked to an administrative or legal case are stored immutably, every action on them is recorded in a
tamper-evident log, and the integrity of that log is **anchored on a public blockchain** so a third party can
verify it without trusting the operator. An AI agent helps classify the evidence and detect personal data to redact,
with a human always approving.

It joins his two profiles in one project: **enterprise .NET** + **blockchain**. The audience is recruiters
and technical interviewers: clean, idiomatic code that he can explain in a 30-minute walkthrough.

Rules:
- Fictional, generic domain (a public administration / inspection body). **Never** mention real clients, police forces, former employers or internal project names.
- Code, comments, commits and docs in **English**. Sample data may be in Spanish.
- **No personal data or evidence content ever goes on-chain**: only hashes / Merkle roots.

## 2. Domain

### Concepts
- **Case file** (`CaseFile`): container of evidence. Reference like `CF-2027-000123`, title, status (`Open`, `Sealed`, `Archived`).
- **Evidence item** (`EvidenceItem`): a file (photo, PDF, video, audio, document) in a case file. Stores: original filename, content type, size, **SHA-256**, blob location, uploader, upload time, classification, tags, redaction status. Content is **immutable**: a redacted version is a *new derived item* linked to the original, never an overwrite.
- **Custody event** (`CustodyEvent`): append-only record of every action: `Registered`, `Viewed`, `Downloaded`, `Transferred` (custodian change), `Classified`, `RedactionProposed`, `RedactionApproved`, `Exported`, `Sealed`. Fields: sequence number, item id, actor, action, timestamp, details (JSON), `PreviousHash`, `Hash`.
- **Hash chain**: `Hash = SHA256(canonical JSON of event fields + PreviousHash)`. Altering any past event breaks every following hash.
- **Anchor batch** (`AnchorBatch`): every N minutes (configurable) or every M events, the new event hashes form a **Merkle tree**. Its root is written to a smart contract. Stores: batch id, from/to sequence, Merkle root, chain id, contract address, tx hash, block number, status (`Pending`, `Submitted`, `Confirmed`, `Failed`).
- **Verification**: given an evidence file (or an event id), the system returns: recomputed file hash vs stored hash, hash-chain integrity from that event, the **Merkle proof**, and the on-chain root read from the contract → `Verified` / `Tampered` / `NotYetAnchored`.

### Business rules
1. The file hash is calculated **server-side while streaming** the upload (never trust a client hash; a client hash may be sent and compared).
2. Duplicate files (same SHA-256 in the same case file) are rejected with a clear 409 error.
3. A `Sealed` case file accepts no new evidence or redactions; viewing and verification are still allowed (and logged).
4. Only a user with role `Custodian` can transfer custody or seal; `Investigator` uploads and views; `Auditor` only verifies and reads logs.
5. Every read of evidence content (download/preview) creates a `Viewed`/`Downloaded` custody event. Listing metadata does not.
6. AI suggestions (classification, PII) are **proposals**. They only become effective when a human approves them (custody event with the approver).
7. Custody events are never updated or deleted (enforce in code and in the DB: no UPDATE/DELETE grants, or a trigger that raises).

## 3. Architecture

```mermaid
flowchart LR
    ui[Angular SPA] -->|OIDC| kc[Keycloak]
    ui -->|REST + JWT| api[Evidence API]
    api -->|stream upload/download| blob[(Blob Storage<br/>Azurite locally)]
    api -->|EF Core| db[(PostgreSQL<br/>evidence + custody log)]
    api -- outbox --> worker[Anchoring Worker]
    worker -->|Nethereum| chain[(EVM chain<br/>Anvil locally · Arbitrum Sepolia)]
    api --> ai[Analysis Service<br/>Agent Framework]
    ai --> llm[(Ollama)]
    verifier([External verifier]) -->|GET /verify| api
```

### Services / projects
| Project | Responsibility |
|---|---|
| `CustodyChain.AppHost` | Aspire 17: PostgreSQL, Azurite, Keycloak, Ollama, **Anvil** container, services, Angular app |
| `CustodyChain.ServiceDefaults` | OpenTelemetry, health checks, resilience |
| `Evidence.Domain` | Aggregates `CaseFile`, `EvidenceItem`; `CustodyEvent`, hash chain logic, Merkle tree (pure C#, fully unit-tested) |
| `Evidence.Application` | Use cases, ports (`IEvidenceStorage`, `ICustodyLog`, `IAnchorRegistry`, `IEvidenceAnalyzer`) |
| `Evidence.Infrastructure` | EF Core (PostgreSQL), Azure Blob adapter, outbox, Nethereum adapter |
| `Evidence.Api` | Minimal APIs, auth policies, streaming endpoints, verification endpoint |
| `Anchoring.Worker` | `BackgroundService`: builds Merkle batches, sends tx, waits for confirmations, retries |
| `Analysis.Api` | AI agent: text extraction, classification, PII detection → proposals |
| `contracts/` | **Foundry** project with `EvidenceAnchor.sol` + tests + deploy script |
| `web/` | Angular app |

Keep it as **3 deployable services + worker** (Evidence API, Analysis API, Anchoring Worker). Don't over-split.

## 4. Tech stack

- .NET 10, Aspire 17 (see `SHARED-LESSONS.md`), Central Package Management, `.slnx`.
- **PostgreSQL + EF Core 10** (`Aspire.Hosting.PostgreSQL`, `Aspire.Npgsql.EntityFrameworkCore.PostgreSQL`). Migrations in the repo, applied at startup in Development only (or with a migration service in the AppHost).
- **Blob storage**: `Aspire.Hosting.Azure.Storage` with `.RunAsEmulator()` (Azurite) + `Aspire.Azure.Storage.Blobs`. Container per case file; blob name = SHA-256. Stream with `OpenReadAsync` / `UploadAsync(stream)`; support HTTP **Range** requests for video.
- **Auth**: Keycloak (`Aspire.Hosting.Keycloak` / `Aspire.Keycloak.Authentication`, currently preview), realm imported from `keycloak/realm-export.json`, roles `Investigator`, `Custodian`, `Auditor`, demo users. JWT bearer in the APIs, authorization policies per role.
- **Blockchain**:
  - Solidity ^0.8.x with **Foundry** (forge tests, fuzz tests, `script/Deploy.s.sol`).
  - Locally: **Anvil** container in the AppHost (`ghcr.io/foundry-rs/foundry`, command `anvil --host 0.0.0.0`), contract deployed automatically on startup (deploy step or worker bootstrap) using Anvil's well-known dev key.
  - Public demo: **Arbitrum Sepolia** (cheap, matches his previous FRE token on Arbitrum). RPC URL and private key via user secrets / environment variables, **never committed**.
  - .NET client: **Nethereum** (`Nethereum.Web3` 7.x) with typed contract service generated from the ABI.
- **AI**: Microsoft Agent Framework + Ollama (`qwen3:4b-instruct`). PDF/text extraction with a library like PdfPig; images described only if a vision model is configured (optional).
- **Frontend**: latest Angular (standalone components, signals, new control flow, `HttpClient` interceptors for the JWT, OIDC with `angular-auth-oidc-client`), added to the AppHost with `Aspire.Hosting.JavaScript`. He has ~3 years of Angular: it should look professional, not flashy.
- **Tests**: xUnit v3 on MTP; Testcontainers (PostgreSQL, Azurite) or `Aspire.Hosting.Testing` for integration tests; Foundry tests for the contract.

## 5. Smart contract (`contracts/src/EvidenceAnchor.sol`)

Minimal and auditable:
- `event RootAnchored(uint256 indexed batchId, bytes32 indexed merkleRoot, uint64 fromSeq, uint64 toSeq, uint256 timestamp);`
- `function anchor(uint256 batchId, bytes32 merkleRoot, uint64 fromSeq, uint64 toSeq) external onlyAnchorer`
- `function getRoot(uint256 batchId) external view returns (bytes32 root, uint64 fromSeq, uint64 toSeq, uint256 timestamp)`
- `function verify(uint256 batchId, bytes32 leaf, bytes32[] calldata proof) external view returns (bool)` using OpenZeppelin `MerkleProof`.
- Access control: OpenZeppelin `AccessControl` with `ANCHORER_ROLE`; batch ids strictly increasing; a root cannot be overwritten.
- Custom errors, NatSpec comments, gas-conscious storage (pack `fromSeq`/`toSeq`/timestamp).
- Foundry tests: happy path, roles, no overwrite, ordering, Merkle verification incl. fuzzing. Aim for 100% coverage (he did that before in his NFT marketplace project).

**Merkle tree must be byte-for-byte compatible** between C# and Solidity: leaves = `keccak256(bytes.concat(keccak256(abi.encode(eventHash))))` (OpenZeppelin double-hash convention), sorted-pair hashing like `MerkleProof`. Add a test that builds a tree in C#, generates a proof, and verifies it with the deployed contract on Anvil.

## 6. API (first version)

| Method | Route | Role | Notes |
|---|---|---|---|
| POST | `/api/case-files` | Investigator | create case file |
| GET | `/api/case-files/{id}` | any | metadata + items |
| POST | `/api/case-files/{id}/evidence` | Investigator | multipart streaming upload, max size configurable (e.g. 500 MB), hash on the fly |
| GET | `/api/evidence/{id}` | any | metadata |
| GET | `/api/evidence/{id}/content` | Investigator, Custodian | streaming + Range, logs `Downloaded` |
| POST | `/api/evidence/{id}/transfer` | Custodian | new custodian |
| POST | `/api/case-files/{id}/seal` | Custodian | |
| GET | `/api/evidence/{id}/custody` | any | ordered custody log |
| POST | `/api/evidence/{id}/analysis` | Investigator | ask the AI for classification + PII proposals |
| POST | `/api/evidence/{id}/proposals/{pid}/approve` | Custodian | human approval |
| GET | `/api/verify/evidence/{id}` | Auditor / anonymous (configurable) | full verification report |
| POST | `/api/verify/file` | anonymous | upload a file → is it registered? verified? |

Errors as RFC 9457 ProblemDetails. OpenAPI + Scalar in Development.

## 7. AI analysis (Analysis.Api)

- `EvidenceAnalysisAgent` (Agent Framework) receives extracted text + metadata and returns typed `EvidenceAnalysis`:
  `Category` (from a fixed list: `Photograph`, `Report`, `Invoice`, `Identity document`, `Correspondence`, `Other`), `Summary` (Spanish, 1–2 sentences), `Confidence`, `PiiFindings[]` (type: `DNI/NIE`, `Email`, `Phone`, `IBAN`, `Address`, `Name`; text span offsets; confidence).
- **Hybrid PII detection**: deterministic regex validators (DNI/NIE check letter, IBAN checksum, email, phone) + the LLM for names/addresses. Regex results are always kept; LLM results are merged and deduplicated. This is a good interview talking point: "don't use an LLM for what a regex can validate".
- Guardrails: category must be in the list, offsets must be inside the text, confidence clamped.
- Redaction (approved by a human): for PDFs, produce a new redacted PDF (black boxes over spans) as a **derived evidence item** with its own hash and custody events. Phase 1 can do it for plain text / PDF text only.
- Unit tests with a fake `IChatClient`; regex validators fully tested with valid/invalid DNI, NIE and IBAN.

## 8. Anchoring worker

- Reads un-anchored custody events in sequence order, builds the batch (size or time threshold), stores `AnchorBatch` as `Pending` in the **same transaction** that marks events (outbox style), then submits the tx.
- Waits N confirmations (configurable; 1 on Anvil), updates `Confirmed` with tx hash and block number.
- Idempotent and restart-safe: if it crashes after sending, it checks the contract (`getRoot(batchId)`) before resending.
- Retries with exponential backoff (Polly via `Microsoft.Extensions.Resilience`). Metrics: batches anchored, pending events, last anchor age, gas used.

## 9. Phases (one PR each, in this order)

1. **Skeleton**: solution, AppHost (PostgreSQL, Azurite), ServiceDefaults, Evidence API with case files + streaming upload + hash + blob storage. Domain tests. CI.
2. **Custody log**: hash-chained `CustodyEvent`, append-only enforcement, `/custody` endpoint, chain integrity verification + tests (including a tampering test).
3. **Smart contract**: Foundry project, contract + full tests, deploy script, CI job for `forge test`.
4. **Anchoring**: Anvil in AppHost, auto deploy, Merkle tree in C# (compatible with OpenZeppelin), worker, verification endpoint. End-to-end test on Anvil.
5. **Auth**: Keycloak realm, roles, policies, demo users.
6. **AI analysis**: Analysis API, agent, regex validators, proposals + approval, derived redacted items.
7. **Angular front-end**: login, case file list, upload with progress, custody timeline, verification page (public), proposals inbox.
8. **Public testnet**: Arbitrum Sepolia config, deployed contract address in README, link to the block explorer.
9. **Polish**: README with GIF, architecture doc, ADRs, demo script for interviews.

## 10. ADRs to write
- 0001 Hash-chained custody log + periodic Merkle anchoring (vs. one tx per event: cost, privacy, throughput).
- 0002 Only roots on-chain, no personal data (GDPR, right to erasure).
- 0003 PostgreSQL + Blob (vs. Cosmos DB): relational integrity and append-only constraints.
- 0004 Hybrid PII detection (regex + LLM) with human approval.
- 0005 Anvil locally / Arbitrum Sepolia for the public demo.

## 11. Definition of done (per phase)
Build with 0 warnings, tests green (`dotnet test`, `forge test`), README + roadmap + "Current status" below updated, runnable with `dotnet run --project src/CustodyChain.AppHost`.

## 12. Current status
- ✅ Phase 1 (skeleton) done: solution + AppHost (PostgreSQL, Azurite) + Evidence API (create/get case file,
  streaming upload with server-side SHA-256, 409 on duplicates / sealed, ProblemDetails) + unit and Testcontainers
  integration tests + CI.
- ✅ Phase 2 (custody log) done: hash-chained append-only `CustodyEvent` (single global chain, advisory-lock
  serialised, gapless), DB triggers against UPDATE/DELETE/TRUNCATE, `ChainVerifier` + `GET /api/custody/verify`,
  events `Registered/Downloaded/Viewed/Transferred/Sealed`, endpoints `evidence/{id}`, `/content` (Range),
  `/transfer`, `/custody`, `case-files/{id}/seal`, tampering tests against real PostgreSQL, canonical format in
  `docs/custody-log.md` and an independent Python verifier. Actor is still the placeholder `anonymous` (phase 5).
- ✅ Phase 3 (smart contract) done: `contracts/` Foundry project (Solidity 0.8.28, OpenZeppelin 5.7.0 and forge-std
  as git submodules), `EvidenceAnchor.sol` (`anchor`, `getRoot`, `verify`, `leafOf`, `RootAnchored`, custom errors),
  30 forge tests incl. fuzzing with 100 % coverage of the contract, `script/Deploy.s.sol`, CI job `forge test`.
  Verified by deploying to a local Anvil. Extra invariants: `fromSeq` ≥ 1, `fromSeq` ≤ `toSeq`, no overlap with the
  previous batch's range.
- ✅ Phase 4 (anchoring) done: C# `MerkleTree` (OpenZeppelin-compatible, own Keccak-256), `AnchorBatch` outbox
  (`anchor_batches`, `anchor_deployments`), `Anchoring.Worker` (size/age batching, Nethereum adapter, confirmations,
  idempotent crash recovery, Polly backoff, metrics), Anvil container in the AppHost with automatic contract deploy,
  `GET /api/verify/evidence/{id}` + `POST /api/verify/file` (`Verified`/`Tampered`/`NotYetAnchored` with Merkle proofs),
  E2E tests on Anvil incl. tail-rewrite and truncation attacks. See `docs/anchoring.md`.
- ✅ Phase 5 (auth) done: Keycloak in the AppHost (port 8080) importing `keycloak/realm-export.json` (roles
  `Investigator`/`Custodian`/`Auditor`, demo users, PKCE client for the SPA, password-grant client for scripts/tests),
  JWT bearer via `Aspire.Keycloak.Authentication`, one policy per capability, secure-by-default fallback policy,
  actor = token `preferred_username`, `Verification:AllowAnonymous` (default true), tests against a real Keycloak
  container. See `docs/auth.md`.
- ✅ Phase 6 (AI analysis) done: `Analysis.Api` (Agent Framework on Ollama `qwen3:4b-instruct`, internal service that only sees
  extracted text), hybrid PII detection (validators for DNI/NIE, IBAN, e-mail, phone; the model adds names and
  addresses; guardrails after the model), `analysis_proposals`, `POST /api/evidence/{id}/analysis`,
  `GET .../proposals`, `POST .../proposals/{pid}/approve` (Custodian), `Classified`/`RedactionProposed`/
  `RedactionApproved` events naming the approver, redacted copies as derived items (text and PDF, personal data
  removed rather than covered). See `docs/ai-analysis.md`.
- ✅ Phase 7 (Angular front-end) done: `web/` (Angular 22, standalone components, signals, lazy routes) with Keycloak
  login (code + PKCE, `angular-auth-oidc-client`), JWT interceptor, case file list/create/seal, upload with progress,
  custody timeline, public verification page, proposals inbox; added to the AppHost with `Aspire.Hosting.JavaScript`
  (`ng serve` on 4200 proxying `/api`); new read endpoints `GET /api/case-files` and `GET /api/proposals/pending`; CI
  job for the front-end. See `docs/frontend.md`.
- ✅ Phase 8 (public testnet) done: AppHost switches from Anvil to a public network via optional parameters
  (`blockchain-rpc-url`, `blockchain-private-key`, `blockchain-contract-address`, user secrets), explorer links
  (`contractUrl`/`transactionUrl`) in verification proofs and the verify page, runbook in `docs/testnet.md`. The
  contract is **deployed on Arbitrum Sepolia** at `0x1a0ecce72DA11045110B9d8DF2bcD57c107FC277` (address in README and `docs/testnet.md`). The end-to-end run on Sepolia is
  confirmed (upload -> batch 3 anchored -> `Verified` with explorer links).
- 🟡 Phase 9 (polish) docs done: `docs/architecture.md`, ADRs 0001-0005 in `docs/adr/`, `docs/demo-script.md`, README
  restructured (per-phase notes moved to `docs/phases.md`). **Pending**: the demo GIF, recorded after the Sepolia run
  (`docs/testnet.md`).
  The whole AppHost was run end to end for the first time: three wiring bugs fixed (Keycloak HTTPS, service ports, the
  front-end proxy variable), see `docs/roadmap.md`.
