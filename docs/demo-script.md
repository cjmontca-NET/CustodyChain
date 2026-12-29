# Demo script (30 minutes)

A walkthrough for a technical interview. The story: **"how do you make a log believable to someone who does not
trust you?"** Every step below shows one answer and names the code behind it, so you can go deeper wherever the
interviewer pulls.

## Before you start (5 minutes, once)

1. `dotnet run --project src/CustodyChain.AppHost` and wait until the resources are *Running*. The first start
   downloads the language model, so do it well before the call. In Development a batch is cut every 15 seconds
   (`Anchoring.Worker/appsettings.Development.json`), which keeps the demo moving.
2. Open three tabs: the **Aspire dashboard**, the **web app** (<http://localhost:4200>) and, for later, a **private
   window** for the public verification page.
3. Have a short text file with fake personal data ready, for example:

   ```
   Informe de inspección 2027-014. Titular: Marta Ruiz Soler, DNI 12345678Z,
   correo marta.ruiz@example.com, IBAN ES9121000418450200051332.
   ```

4. Optional, for the public-network part: a deployed contract and the secrets from [testnet.md](testnet.md).
   If it is not set up, skip that step and say so: *"locally this is Anvil; the same code points at Arbitrum Sepolia
   by configuration."*

Demo users (development realm only): `investigator`, `custodian`, `auditor`, password `demo`.

## The walkthrough

| Min | Step | Say | Show |
|---|---|---|---|
| 0–3 | **The problem and the picture** | "An audit table can be edited by whoever runs it. I want a third party to verify without trusting me." | [architecture.md](architecture.md) diagram: 3 services + worker, only roots go on-chain |
| 3–7 | **Upload with a server-side hash** | "The hash is computed while the file streams in; I never trust a client hash." | Sign in as `investigator`, create a case file, upload the text file. The progress bar stops at 99 until the server answers; the hash shown is the server's. `MultipartReader` into Blob through a hashing stream, nothing buffered |
| 7–10 | **The custody timeline** | "Every action is an event chained to the previous one." | Open the item: `Registered`. Press *Download*: a new event appears. Listing metadata does not create events (business rule 5). [custody-log.md](custody-log.md) |
| 10–14 | **AI proposes, a person decides** | "Don't use an LLM for what a regex can validate." | *Analyse with AI*. Findings: DNI, IBAN and e-mail come from validators, the name from the model. Sign out, sign in as `custodian`, open **Proposals**, approve. A redacted copy appears as a *new* item with its own hash. [ADR 0004](adr/0004-hybrid-pii-detection-with-human-approval.md), [ai-analysis.md](ai-analysis.md) |
| 14–18 | **Anchoring** | "Per batch, not per event: cost, privacy, throughput." | Dashboard: logs of `anchoring-worker` (batch, tx, confirmed). [ADR 0001](adr/0001-hash-chained-log-with-merkle-anchoring.md), [anchoring.md](anchoring.md) |
| 18–22 | **Verify as a stranger** | "No account, no trust in my UI." | In the private window open `/verify/<id>`: file matches, chain intact, every event *Anchored*. Expand a proof: leaf, siblings, computed root = root on-chain. With a public network, click *View on explorer* and show the `RootAnchored` event |
| 22–27 | **Break it** | "Let me act as a malicious operator." | See below |
| 27–30 | **Limits and what I would do next** | Be honest, it reads as seniority | `NotYetAnchored` for events newer than the last batch; Anvil proves mechanics, only a public chain proves independence; no explicit *reject*; no OCR; Analysis API unauthenticated inside the network ([roadmap.md](roadmap.md), "Still open") |

## Breaking it live (steps 22–27)

Find the PostgreSQL container of this AppHost in the dashboard (do not pick another project's container) and open a
shell on it. Take an event of your item that is already anchored: the timeline shows its sequence number (`<seq>` below).

```bash
PG=<postgres-container>
docker exec -it -e PGPASSWORD="$(docker exec $PG printenv POSTGRES_PASSWORD)" $PG \
  psql -h 127.0.0.1 -U postgres -d evidencedb
```

(Aspire generates the password; it is in the container's environment.)

```sql
-- 1. The database refuses:
UPDATE custody_events SET "Actor" = 'mallory' WHERE "Sequence" = <seq>;
--    ERROR: custody_events is append-only

-- 2. A privileged operator switches the guard off and edits:
ALTER TABLE custody_events DISABLE TRIGGER custody_events_no_update_delete;
UPDATE custody_events SET "Actor" = 'mallory' WHERE "Sequence" = <seq>;
```

Then in the browser reload `/verify/<id>`: the chain breaks at that event and the status is **Tampered**. Say what
this shows: the trigger is a guard, the **hash chain is the detector**, and the **on-chain root is the judge** that
the operator cannot overrule. If asked "and if they recompute every later hash?": the integration tests do exactly
that (`AnchoringTests`) and the root still disagrees, because the chain holds the root of what was true at anchoring
time.

Put it back (`Actor` to `investigator`) and re-enable the trigger:

```sql
UPDATE custody_events SET "Actor" = 'investigator' WHERE "Sequence" = <seq>;
ALTER TABLE custody_events ENABLE TRIGGER custody_events_no_update_delete;
```

Reload the verification page: **Verified** again. (If you edited an event other than one made by `investigator`,
restore its original actor, which you can read before changing it.)

## If something goes wrong

| Symptom | Cause | Fix |
|---|---|---|
| A resource stays *Waiting* | Ollama is still pulling the model | Wait; the demo does not need AI until minute 10 |
| Events stay `NotYetAnchored` | Worker not running, or fewer events than a batch and the age has not elapsed | Check `anchoring-worker` in the dashboard; wait 15 s |
| `/verify` answers 503 | The chain node is unreachable (the API never answers a false `Verified`) | Check the `anvil` resource |
| Sign-in loops | Keycloak not ready, or port 8080 taken | Check `keycloak` in the dashboard |

## Questions to expect

- *Why a Merkle tree and not one transaction per event?* [ADR 0001](adr/0001-hash-chained-log-with-merkle-anchoring.md).
- *GDPR and the right to erasure with a public chain?* [ADR 0002](adr/0002-only-roots-on-chain.md): only opaque roots.
- *Why PostgreSQL and not Cosmos DB?* [ADR 0003](adr/0003-postgresql-and-blob-storage.md): triggers, unique constraints, advisory lock, one transaction.
- *Can the model leak or redact on its own?* [ADR 0004](adr/0004-hybrid-pii-detection-with-human-approval.md): it only proposes, sees text only, and a person approves.
- *How do you know C# and Solidity compute the same tree?* Golden vectors, plus tests where the deployed contract accepts proofs built in C#.
- *What would break first at scale?* The single serialised writer of the chain; the answer is partitioning by case file with one root per partition, at the cost of more transactions.
