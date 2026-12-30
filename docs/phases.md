# What each phase delivered

The per-phase notes that used to live in the README, newest first. The plan and what is still open are in
[roadmap.md](roadmap.md).

## Phase 8

- **Public network ready**: the AppHost anchors on a local Anvil by default and on **Arbitrum Sepolia** when you set an
  RPC URL and an anchorer key as user secrets. The RPC URL and key never touch the repo.
- **Verifiable by anyone**: every proof links the contract and the transaction on the block explorer, so a third party
  can check the anchored root without our API.
- **Deployed contract**: deployed (see the table). Runbook: [docs/testnet.md](testnet.md).

  | Network | Contract | Explorer |
  |---|---|---|
  | Arbitrum Sepolia (421614) | `0x1a0ecce72DA11045110B9d8DF2bcD57c107FC277` | [View on Arbiscan](https://sepolia.arbiscan.io/address/0x1a0ecce72DA11045110B9d8DF2bcD57c107FC277) |

## Phase 7

- **Angular app** (`web/`, standalone components, signals, new control flow, lazy routes) with a Keycloak login
  (`angular-auth-oidc-client`, authorization code + PKCE: no secret in the browser) and an interceptor that adds the JWT
  to `/api` calls only.
- **Case files**: list, create, seal (Custodian), and **upload with a progress bar**. The hash shown afterwards is the one
  the server calculated while the file streamed in.
- **Custody timeline** per evidence item, with transfer (Custodian) and an explicit *Download* (reading content is a
  custody event, so nothing is fetched just by opening a page).
- **Public verification page**, no account: by item id or by dropping a file. It the recomputed file hash, the
  replayed hash chain and, per event, the Merkle proof with contract, transaction and both roots.
- **Proposals inbox** for Custodians: every AI proposal waiting for a decision, across case files, with one-click approval
  that reports conflicts (someone decided first) instead of hiding them.
- The UI only hides what a role cannot do; the API stays the authority (403 is shown as a message).
- `ng serve` proxies `/api` to the Evidence API, so the browser talks to one origin and no CORS is configured.
- Two read endpoints were added for it: `GET /api/case-files` and `GET /api/proposals/pending`.
- Details: [docs/frontend.md](frontend.md).

## Phase 6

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
- Details: [docs/ai-analysis.md](ai-analysis.md).

## Phase 5

- **Keycloak in the AppHost** with a committed realm (`keycloak/realm-export.json`): three roles, three demo users,
  a PKCE client for the future Angular app and a password-grant client for scripts and tests.
- **JWT bearer + one policy per capability** on every endpoint, secure by default (the fallback policy requires a
  signed-in user). Auditors read and verify but never touch the content; only Custodians transfer or seal.
- **Real actor**: the custody log records the token's username instead of `anonymous`.
- **Verification stays public** (`Verification:AllowAnonymous`, default `true`; file checks are always public).
- Tests run against a **real Keycloak container** importing the same realm: role matrix, forged tokens, ProblemDetails
  for 401/403 and "a denied request leaves no custody event".
- Details: [docs/auth.md](auth.md).

## Phase 4

- **Anchoring worker** (`Anchoring.Worker`): cuts batches by size or age, stores them as `Pending` in an outbox,
  sends the root with Nethereum, waits for confirmations. Idempotent and restart-safe: it asks the contract before
  resending. Metrics and exponential backoff included.
- **C# Merkle tree compatible with OpenZeppelin**, with its own Keccak-256. Tests build trees in C# and the deployed
  contract (on Anvil) accepts every proof.
- **Aspire AppHost** adds an Anvil container; the worker deploys `EvidenceAnchor` on first start.
- **Public verification** — `GET /api/verify/evidence/{id}` and `POST /api/verify/file` return `Verified` /
  `Tampered` / `NotYetAnchored` with Merkle proofs. Tests rewrite the whole log tail with recomputed hashes and delete
  the latest events: the hash chain alone is fooled, **the on-chain root is not**.
- Details: [docs/anchoring.md](anchoring.md).

## Phase 3

- **`EvidenceAnchor.sol`** (`contracts/`, Solidity 0.8.28, Foundry, OpenZeppelin 5.7): stores only batch Merkle
  roots and sequence ranges — never personal data or evidence content. `ANCHORER_ROLE` writes, batch ids are
  strictly increasing, ranges cannot overlap and a root can never be overwritten. `getRoot`, `verify` (OpenZeppelin
  `MerkleProof`) and `leafOf` (the double-hash leaf convention shared with the C# side in phase 4).
- **29 unit/fuzz tests + 1 deploy-script test, 100 % line/statement/branch/function coverage** of the contract.
- **Deploy script** for Anvil and Arbitrum Sepolia; the key is passed to `forge` and never lives in the repo.
- Details and how to run it: [contracts/README.md](../contracts/README.md).

## Phase 2

- **Hash-chained, append-only custody log.** Every event carries `PreviousHash` and
  `Hash = SHA-256(canonical JSON)`; altering, deleting or reordering any past event is detected. Events are
  written in the same transaction as the change they describe, serialised with an advisory lock so the sequence
  is gapless. Details: [docs/custody-log.md](custody-log.md).
- **Append-only enforced at three levels:** no setters / `SaveChanges` guard in code, `BEFORE UPDATE/DELETE/TRUNCATE`
  triggers in PostgreSQL, and hash-chain verification (`GET /api/custody/verify`).
- **Tampering tests against a real database:** the attacker switches the trigger off and edits, deletes or
  "carefully forges" events; the chain reports exactly where it breaks.
- **Independent verification:** a canonical, language-neutral JSON format and a 60-line
  [Python verifier](examples/verify_custody_log.py) (standard library only) that recomputes the hashes from
  the API output.
- **Content streaming with Range** (video seeking) where only the first request of a transfer is logged
  (`Downloaded` / `Viewed`), the SHA-256 is the strong `ETag`, and sealed case files can still be read.
- **Optimistic concurrency** on sealing and custody transfers, so two simultaneous requests cannot both succeed
  and log contradictory events.

## Phase 1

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

