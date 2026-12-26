# CustodyChain

[![CI](https://github.com/cjmontca-NET/CustodyChain/actions/workflows/ci.yml/badge.svg)](https://github.com/cjmontca-NET/CustodyChain/actions/workflows/ci.yml)

Digital evidence management with a **verifiable chain of custody**: files linked to a case are stored
immutably, every action is recorded in a tamper-evident log, and the log's integrity is anchored on a public
blockchain so a third party can verify it without trusting the operator. Only hashes / Merkle roots ever go
on-chain — never personal data or evidence content.

> Portfolio project: enterprise .NET 10 + Aspire 17 + blockchain (Solidity/Foundry/Nethereum) + AI-assisted
> classification with a human always approving. Fictional, generic domain (a public inspection body).

## Status

Phase 8 of 9 is done in code (the testnet deployment itself is pending) — see [docs/roadmap.md](docs/roadmap.md). The system ingests evidence through a streaming
upload that hashes the file server-side, serves it back with HTTP Range support, and records everything that
happens to it in a **tamper-evident, hash-chained custody log**. A worker batches the log into **Merkle trees and
anchors their roots on-chain** (`EvidenceAnchor`), so anyone can verify an item, or just a file, **without trusting
the operator**. Access is controlled by **Keycloak** (roles `Investigator`, `Custodian`, `Auditor`) and every custody
event records the signed-in user. An **AI agent proposes** a category and the personal data to redact, and a Custodian
**approves** before anything changes. An **Angular app** puts all of it in a browser, including a public verification page.

## What phase 8 shows

- **Public network ready**: the AppHost anchors on a local Anvil by default and on **Arbitrum Sepolia** when you set an
  RPC URL and an anchorer key as user secrets. The RPC URL and key never touch the repo.
- **Verifiable by anyone**: every proof links the contract and the transaction on the block explorer, so a third party
  can check the anchored root without our API.
- **Deployed contract**: *pending, needs a funded wallet*. Runbook: [docs/testnet.md](docs/testnet.md).

  | Network | Contract | Explorer |
  |---|---|---|
  | Arbitrum Sepolia (421614) | `0x…` _not deployed yet_ | `https://sepolia.arbiscan.io/address/<contract>` |

## What phase 7 shows

- **Angular app** (`web/`, standalone components, signals, new control flow, lazy routes) with a Keycloak login
  (`angular-auth-oidc-client`, authorization code + PKCE: no secret in the browser) and an interceptor that adds the JWT
  to `/api` calls only.
- **Case files**: list, create, seal (Custodian), and **upload with a progress bar**. The hash shown afterwards is the one
  the server calculated while the file streamed in.
- **Custody timeline** per evidence item, with transfer (Custodian) and an explicit *Download* (reading content is a
  custody event, so nothing is fetched just by opening a page).
- **Public verification page**, no account: by item id or by dropping a file. It shows the recomputed file hash, the
  replayed hash chain and, per event, the Merkle proof with contract, transaction and both roots.
- **Proposals inbox** for Custodians: every AI proposal waiting for a decision, across case files, with one-click approval
  that reports conflicts (someone decided first) instead of hiding them.
- The UI only hides what a role cannot do; the API stays the authority (403 is shown as a message).
- `ng serve` proxies `/api` to the Evidence API, so the browser talks to one origin and no CORS is configured.
- Two read endpoints were added for it: `GET /api/case-files` and `GET /api/proposals/pending`.
- Details: [docs/frontend.md](docs/frontend.md).

## What phase 6 shows

- **Analysis API** (`Analysis.Api`, internal): a Microsoft Agent Framework agent on Ollama (`qwen3:4b-instruct`) classifies the
  evidence and finds names and addresses. **Regex validators decide everything with a checksum** (DNI/NIE check letter,
  IBAN mod 97, e-mail, phone): "don't use an LLM for what a regex can validate". Guardrails check the model's answer:
  fixed category list, clamped confidence, offsets located in the real text and never trusted from the model.
- **Proposals, not actions**: `POST /api/evidence/{id}/analysis` stores pending proposals; a Custodian approves them
  and each effect is a custody event naming the approver (`Classified`, `RedactionApproved`).
- **Redaction as removal**: an approved redaction creates a **derived item** with its own hash (text or PDF) from which
  the personal data is *absent*, not covered. The original is never touched.
- **No personal data in logs or proposals**, only offsets and counts; the model only ever sees extracted text.
- If the model is down, the validators still produce a redaction proposal.
- Tests: validators with valid and invalid DNI/NIE/IBAN, agent with a scripted `IChatClient`, redaction (checks the PDF's
  text and raw bytes), the full flow on real PostgreSQL/Azurite/Keycloak and the real HTTP seam between the two services.
- Details: [docs/ai-analysis.md](docs/ai-analysis.md).

## What phase 5 shows

- **Keycloak in the AppHost** with a committed realm (`keycloak/realm-export.json`): three roles, three demo users,
  a PKCE client for the future Angular app and a password-grant client for scripts and tests.
- **JWT bearer + one policy per capability** on every endpoint, secure by default (the fallback policy requires a
  signed-in user). Auditors read and verify but never touch the content; only Custodians transfer or seal.
- **Real actor**: the custody log records the token's username instead of `anonymous`.
- **Verification stays public** (`Verification:AllowAnonymous`, default `true`; file checks are always public).
- Tests run against a **real Keycloak container** importing the same realm: role matrix, forged tokens, ProblemDetails
  for 401/403 and "a denied request leaves no custody event".
- Details: [docs/auth.md](docs/auth.md).

## What phase 4 shows

- **Anchoring worker** (`Anchoring.Worker`): cuts batches by size or age, stores them as `Pending` in an outbox,
  sends the root with Nethereum, waits for confirmations. Idempotent and restart-safe: it asks the contract before
  resending. Metrics and exponential backoff included.
- **C# Merkle tree compatible with OpenZeppelin**, with its own Keccak-256. Tests build trees in C# and the deployed
  contract (on Anvil) accepts every proof.
- **Aspire AppHost** adds an Anvil container; the worker deploys `EvidenceAnchor` on first start.
- **Public verification** — `GET /api/verify/evidence/{id}` and `POST /api/verify/file` return `Verified` /
  `Tampered` / `NotYetAnchored` with Merkle proofs. Tests rewrite the whole log tail with recomputed hashes and delete
  the latest events: the hash chain alone is fooled, **the on-chain root is not**.
- Details: [docs/anchoring.md](docs/anchoring.md).

## What phase 3 shows

- **`EvidenceAnchor.sol`** (`contracts/`, Solidity 0.8.28, Foundry, OpenZeppelin 5.7): stores only batch Merkle
  roots and sequence ranges — never personal data or evidence content. `ANCHORER_ROLE` writes, batch ids are
  strictly increasing, ranges cannot overlap and a root can never be overwritten. `getRoot`, `verify` (OpenZeppelin
  `MerkleProof`) and `leafOf` (the double-hash leaf convention shared with the C# side in phase 4).
- **29 unit/fuzz tests + 2 deploy-script tests, 100 % line/statement/branch/function coverage** of the contract.
- **Deploy script** for Anvil and Arbitrum Sepolia; the key is passed to `forge` and never lives in the repo.
- Details and how to run it: [contracts/README.md](contracts/README.md).

## What phase 2 shows

- **Hash-chained, append-only custody log.** Every event carries `PreviousHash` and
  `Hash = SHA-256(canonical JSON)`; altering, deleting or reordering any past event is detected. Events are
  written in the same transaction as the change they describe, serialised with an advisory lock so the sequence
  is gapless. Details: [docs/custody-log.md](docs/custody-log.md).
- **Append-only enforced at three levels:** no setters / `SaveChanges` guard in code, `BEFORE UPDATE/DELETE/TRUNCATE`
  triggers in PostgreSQL, and hash-chain verification (`GET /api/custody/verify`).
- **Tampering tests against a real database:** the attacker switches the trigger off and edits, deletes or
  "carefully forges" events; the chain reports exactly where it breaks.
- **Independent verification:** a canonical, language-neutral JSON format and a 60-line
  [Python verifier](docs/examples/verify_custody_log.py) (standard library only) that recomputes the hashes from
  the API output.
- **Content streaming with Range** (video seeking) where only the first request of a transfer is logged
  (`Downloaded` / `Viewed`), the SHA-256 is the strong `ETag`, and sealed case files can still be read.
- **Optimistic concurrency** on sealing and custody transfers, so two simultaneous requests cannot both succeed
  and log contradictory events.

## What phase 1 showed

- **Streaming upload with on-the-fly SHA-256.** The multipart body is read with `MultipartReader` straight into
  Azure Blob Storage through a hashing stream; nothing is buffered in memory or on disk, so large files are cheap.
  The client may send `X-Content-Sha256`; it is only *compared* with the server-computed hash (422 on mismatch).
- **Content-addressed blobs.** One container per case file, blob name = SHA-256. The hash is unknown until the
  stream ends, so the upload lands in a temporary blob and is then copied server-side to its final name
  (race-safe when the same file is uploaded concurrently).
- **Business rules in the domain**, unit-tested without infrastructure: duplicate hash in the same case file
  → `409`; a sealed case file accepts no evidence → `409`. The duplicate rule is also a unique index in PostgreSQL,
  which arbitrates concurrent uploads.
- **Errors as RFC 9457 ProblemDetails**; OpenAPI + Scalar in Development.
- **Aspire AppHost** starting PostgreSQL and Azurite; EF Core migrations applied at startup in Development only.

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
