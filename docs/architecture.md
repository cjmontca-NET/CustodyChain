# Architecture

CustodyChain stores evidence files, records every action on them in a tamper-evident log, and anchors that log on a
public blockchain so a third party can verify it without trusting the operator. This page is the map; each area has
its own document and the decisions are in [adr/](adr/README.md).

## Components

```mermaid
flowchart LR
    ui[Angular SPA<br/>:4200] -->|OIDC code + PKCE| kc[Keycloak<br/>:8080]
    ui -->|REST + JWT, /api proxy| api[Evidence API]
    verifier([External verifier]) -->|GET /api/verify/...| api
    api -->|stream upload / download| blob[(Blob Storage<br/>Azurite)]
    api -->|EF Core| db[(PostgreSQL<br/>evidence + custody log<br/>+ anchor batches)]
    api -->|extracted text only| ai[Analysis API]
    ai --> llm[(Ollama<br/>qwen3:4b-instruct)]
    api -->|getRoot| chain[(EVM chain<br/>Anvil · Arbitrum Sepolia)]
    worker[Anchoring Worker] -->|reads events,<br/>writes batches| db
    worker -->|anchor tx<br/>Nethereum| chain
```

| Deployable | Responsibility | Talks to |
|---|---|---|
| **Evidence API** | Case files, evidence, custody log, proposals, verification; authorisation | PostgreSQL, Blob, Keycloak (JWT keys), Analysis API, chain (read) |
| **Anchoring Worker** | Cuts batches, builds Merkle trees, sends and confirms the anchor transaction | PostgreSQL, chain (write) |
| **Analysis API** | Classification and PII detection on extracted text. Internal, stateless | Ollama |
| **Angular app** | Browser UI, including a public verification page | Keycloak, Evidence API |

Three services and a worker: deliberately not split further. The AppHost (`CustodyChain.AppHost`) wires everything
for local development: PostgreSQL, Azurite, Keycloak, Ollama, Anvil, the services and the Angular dev server.

## Layers inside the Evidence API

```mermaid
flowchart TB
    api[Evidence.Api<br/>minimal APIs, policies, ProblemDetails] --> app[Evidence.Application<br/>use cases + ports]
    infra[Evidence.Infrastructure<br/>EF Core, Blob, Nethereum, outbox] --> app
    app --> dom[Evidence.Domain<br/>aggregates, hash chain, Merkle tree<br/>pure C#]
    worker[Anchoring.Worker] --> app
    worker --> infra
```

Dependencies point inwards. The domain has no framework references and is covered by unit tests with fakes; the use
cases talk to ports (`IEvidenceStorage`, `ICustodyLog`, `IAnchorRegistry`, `IEvidenceAnalyzer`), and the adapters are
tested against real PostgreSQL, Azurite, Anvil and Keycloak containers.

## The central flow: from upload to verified

```mermaid
sequenceDiagram
    participant U as Investigator
    participant A as Evidence API
    participant B as Blob + PostgreSQL
    participant W as Anchoring Worker
    participant C as Chain
    participant V as Anyone
    U->>A: upload (stream)
    A->>B: blob + item + Registered event (one transaction)
    Note over A,B: event.Hash = SHA-256(canonical JSON + previousHash)
    loop every N minutes or M events
        W->>B: new events -> Merkle tree -> batch (Pending)
        W->>C: anchor(batchId, root, fromSeq, toSeq)
        C-->>W: confirmed (tx hash, block)
    end
    V->>A: GET /api/verify/evidence/{id}
    A->>B: re-hash the file, re-check the chain, build the Merkle proof
    A->>C: getRoot(batchId)
    A-->>V: Verified / Tampered / NotYetAnchored + proof + explorer links
```

## Trust boundaries

| Boundary | What crosses | Rule |
|---|---|---|
| Browser → API | Bearer JWT from Keycloak | Policies per capability; fallback policy denies anything unannotated. UI role checks are cosmetic ([auth.md](auth.md)) |
| API → Analysis API | Extracted text | No file, user or case; the service is internal and unauthenticated by design ([ai-analysis.md](ai-analysis.md)) |
| Services → chain | Merkle root, sequence range | Nothing else ([ADR 0002](adr/0002-only-roots-on-chain.md)); the signing key lives in the worker only |
| Verifier → API | A file or an item id | Anonymous by default; a file is hashed and never stored |

## What protects what

| Attack | Stopped by |
|---|---|
| Edit or delete an event in the middle | Append-only triggers; the hash chain |
| Edit an event and recompute every later hash | The on-chain Merkle root |
| Delete the latest events | The on-chain Merkle root |
| Replace the stored file | Recomputed SHA-256 vs the one in the log |
| Make the AI redact or reclassify on its own | Proposals only take effect with a Custodian's approval, recorded as an event |
| Leak personal data through the ledger | Only roots are written ([ADR 0002](adr/0002-only-roots-on-chain.md)) |

Limits are in [roadmap.md](roadmap.md) ("Still open"): events newer than the last batch rely on the hash chain until
anchored; `Verified` on a local Anvil proves the mechanics, not independence.

## Where to read next

| Topic | Document |
|---|---|
| Event format, canonical JSON, independent verifier | [custody-log.md](custody-log.md) |
| Merkle tree, batching, verification, configuration | [anchoring.md](anchoring.md) |
| Contract | [../contracts/README.md](../contracts/README.md) |
| Keycloak, roles, policies | [auth.md](auth.md) |
| AI agent, PII, redaction | [ai-analysis.md](ai-analysis.md) |
| Front-end | [frontend.md](frontend.md) |
| Public testnet | [testnet.md](testnet.md) |
