# CustodyChain

[![CI](https://github.com/cjmontca-NET/CustodyChain/actions/workflows/ci.yml/badge.svg)](https://github.com/cjmontca-NET/CustodyChain/actions/workflows/ci.yml)

Digital evidence management with a **verifiable chain of custody**: files linked to a case are stored
immutably, every action is recorded in a tamper-evident log, and the log's integrity is anchored on a public
blockchain so a third party can verify it without trusting the operator. Only hashes / Merkle roots ever go
on-chain — never personal data or evidence content.

> Portfolio project: enterprise .NET 10 + Aspire 17 + blockchain (Solidity/Foundry/Nethereum) + AI-assisted
> classification with a human always approving. Fictional, generic domain (a public inspection body).

## Status

Phase 1 of 9 is done — see [docs/roadmap.md](docs/roadmap.md). Today the system can create case files and
ingest evidence through a streaming upload that hashes the file server-side. The custody log, blockchain
anchoring, authentication, AI analysis and the Angular front-end come in the next phases.

## What phase 1 shows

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
| `src/CustodyChain.AppHost` | Aspire 17 orchestration: PostgreSQL, Azurite, Evidence API |
| `src/CustodyChain.ServiceDefaults` | OpenTelemetry, health checks (`/health`, `/alive`), resilience, service discovery |
| `src/Evidence.Domain` | `CaseFile` aggregate, `EvidenceItem`, value objects (`Sha256Hash`, `CaseFileReference`) — pure C# |
| `src/Evidence.Application` | Use cases and ports (`IEvidenceStorage`, `ICaseFileRepository`), `HashingReadStream` |
| `src/Evidence.Infrastructure` | EF Core (PostgreSQL) + migrations, Azure Blob adapter |
| `src/Evidence.Api` | Minimal APIs, ProblemDetails mapping, OpenAPI/Scalar |
| `tests/Evidence.Domain.Tests` | Domain + application unit tests (fakes, no containers) |
| `tests/Evidence.Api.IntegrationTests` | Real API against PostgreSQL + Azurite via Testcontainers |

## Run it

Requirements: .NET SDK 10, Docker.

```bash
dotnet run --project src/CustodyChain.AppHost
```

Open the Aspire dashboard (URL printed in the console), find the `evidence-api` endpoint and browse to
`/scalar/v1` for the API reference, or use [`requests.http`](requests.http).

```bash
dotnet build          # 0 warnings (TreatWarningsAsErrors)
dotnet test           # unit + integration (needs Docker)
```

## API (phase 1)

| Method | Route | Notes |
|---|---|---|
| POST | `/api/case-files` | Create a case file (`{ "title": "..." }`) → reference like `CF-2026-000001` |
| GET | `/api/case-files/{id}` | Metadata + evidence items |
| POST | `/api/case-files/{id}/evidence` | `multipart/form-data`, first file part is streamed and hashed; optional `X-Content-Sha256` header |

Authentication/roles arrive in phase 5; until then the actor recorded for every action is `anonymous`.

## Conventions

Code, comments, commits and docs in English. Central Package Management, `.slnx`, warnings as errors.
Specification and rules for AI coding assistants: [AGENTS.md](AGENTS.md).

## License

MIT
