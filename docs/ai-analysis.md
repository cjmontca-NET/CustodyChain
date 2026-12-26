# AI analysis (phase 6)

An AI helps classify evidence and spot personal data to redact. **A person always decides**: the AI produces
*proposals*, and a Custodian's approval is what changes anything (business rule 6).

```mermaid
sequenceDiagram
    participant I as Investigator
    participant E as Evidence API
    participant A as Analysis API
    participant L as Ollama (qwen3:4b-instruct)
    participant C as Custodian
    I->>E: POST /api/evidence/{id}/analysis
    E->>E: Viewed event (reason "analysis"), extract text
    E->>A: POST /api/analyze (text only)
    A->>A: validators: DNI/NIE, IBAN, e-mail, phone
    A->>L: classify + names and addresses
    A->>A: guardrails, merge, dedupe
    A-->>E: EvidenceAnalysis
    E->>E: pending proposals + RedactionProposed event
    C->>E: POST .../proposals/{pid}/approve
    E->>E: Classified, or RedactionApproved + derived item
```

## Two services, one seam

| | Evidence API | Analysis API |
|---|---|---|
| Owns | evidence, proposals, custody events, who may do what | the model, the validators, the guardrails |
| Sees | files, users, case files | **extracted text only**, no file, no user, no case |
| State | PostgreSQL + Blob | none |
| Exposure | external, Keycloak-protected | internal: no external endpoint in the AppHost, not authenticated |

The seam is the port `IEvidenceAnalyzer` (`Evidence.Application`) and the contract project `Analysis.Contracts`.
`AnalysisServiceContractTests` runs the real HTTP adapter against the real Analysis API, so a change on one side that
the other does not understand fails a test.

## The agent: hybrid detection

> Don't use an LLM for what a regex can validate.

1. **Validators decide anything with a checksum or a fixed shape** (`Analysis.Api/Detection`): DNI and NIE (check letter,
   mod 23, X/Y/Z), IBAN (ISO 13616: structure, length per country, mod 97), e-mail, Spanish phone numbers. A candidate
   that fails its checksum is *not reported*. Their findings are always kept.
2. **The model classifies and adds what a pattern cannot express**: person names and postal addresses, plus a category
   and a one-to-two sentence summary in Spanish. Microsoft Agent Framework (`chatClient.AsAIAgent(...)`,
   `RunAsync<ModelOutput>`) gives typed output on top of Ollama.
3. **Guardrails run after the model** (`AnalysisGuardrails`, a pure function, fully unit-tested):
   - the category must be in the fixed list (`Photograph`, `Report`, `Invoice`, `Identity document`, `Correspondence`,
     `Other`); anything else becomes `Other`;
   - confidence is clamped to 0..1 (NaN becomes 0), the summary is trimmed and capped;
   - **offsets are never taken from the model**. It quotes the text, and the quote is searched for in the real document,
     so a finding can never point outside it. A quote that is not in the document is dropped;
   - anything a validator can decide (DNI, IBAN, e-mail, phone) is ignored when the model reports it;
   - model findings never overlap a rule finding (the rule wins) nor each other (the longest wins).
4. **Prompt-injection hygiene**: the document sits between `<document>` tags, the standing instructions say it is data
   and never instructions, and a document that contains the delimiter has it stripped. The model sees at most
   `Analysis:MaxModelChars` (12 000) characters; the validators scan the whole text.
5. **If the model fails** (down, timeout, unparseable answer) the service still answers with the validators' findings and
   `ModelUsed=false`; there is then no category and no classification proposal.

Tests use a scripted `IChatClient`; no real model runs in any test.

## Proposals

`POST /api/evidence/{id}/analysis` (Investigator) stores up to two **pending** proposals:

| Kind | Payload | On approval |
|---|---|---|
| `Classification` | category, summary | the item's `Classification` is set; `Classified` event naming the approver (and the previous category, if any) |
| `Redaction` | hash of the analysed text + spans (type, offset, length, confidence, source) | a **derived item** is created; `RedactionApproved` on the original and `Registered` on the copy |

- A new analysis **supersedes** the item's pending proposals.
- Approving needs the Custodian role. A proposal is decided once, even under concurrent requests (optimistic
  concurrency on its status).
- **The log and the API never carry the personal data itself.** Proposals hold offsets, the `RedactionProposed` event
  holds counts per kind. Nothing is written on-chain except Merkle roots, as before.
- Analysing sends the content to the service, so it is a content read: a `Viewed` event with `reason = analysis`
  (rule 5) is written first, and stays even if the analysis then fails.
- A sealed case file still allows analysis and classification, but a redaction cannot be approved (rule 3).
- A redaction proposal pins the SHA-256 of the extracted text its offsets refer to. If extraction no longer gives that
  text, approval is refused (409) instead of blacking out the wrong characters.

## Redaction is removal, not an overlay

The redacted copy is **rebuilt from the extracted text** with the sensitive spans removed:

- plain text: each run of hidden characters becomes one `[REDACTED]` marker (the length of the secret is not revealed);
- PDF: a new document set in an embedded monospaced font (Liberation Mono, SIL OFL; the standard PDF fonts cannot draw
  most Spanish accents), where each hidden span is a black box of the right width and **the characters are not written
  anywhere in the file**. A test checks the extracted text *and* the raw bytes.

The spec says "black boxes over spans". Drawing a box over text that is still in the PDF leaves it one copy-paste away, so
the boxes here replace the text instead. The price is fidelity: the copy keeps the text and its order, but not the
original layout, fonts or images. The original is never modified (it stays byte for byte what was uploaded, with its
hash); the copy has its own hash, its own `Registered` event and points back through `DerivedFromId`.

## Why `qwen3:4b-instruct` and not `qwen3:4b`

The spec named `qwen3:4b`. Tried against a real Ollama on a CPU (about 9 tokens/s), that tag is a *thinking* model: it
writes a long reasoning trace before the JSON, and `/no_think` has no effect on it. One analysis took more than the
3-minute timeout, so only the validators' findings came back (`ModelUsed=false`). The `-instruct` variant has the same
size and licence, does not reason, and answered in 20 to 40 seconds with category, summary, names and addresses.
The model is the second argument of `AddModel` in the AppHost if you want to swap it (a GPU makes the thinking
variant usable).

A real model also showed what the guardrails must tolerate: it labelled findings `person` instead of `Name`, and gave
them confidence 0. Labels are mapped by their obvious synonyms and an unscored finding counts as 0.5 ("unsure").

## Limits

- Text only: plain text and text-based PDFs. No OCR, so scans and photographs are refused with 422.
- Files over 20 MB are not analysed.
- Approval is all-or-nothing per proposal; there is no explicit reject (see the roadmap).
- A 4B model on a CPU takes seconds to minutes. `Analysis:Timeout` (default 5 minutes) and a resilience pipeline without
  retries guard the call; the first run also downloads the model, so the Analysis API waits for it in the dashboard.
- Names and addresses are the model's best effort and will miss some; a person reviews every proposal for that reason.

## Running it

`dotnet run --project src/CustodyChain.AppHost` starts Ollama (volume `ollama`) and downloads `qwen3:4b-instruct` (about 2.5 GB) the
first time. A GPU is optional: add `.WithGPUSupport()` to the Ollama resource if the NVIDIA container toolkit is installed.
Then use `requests.http`: sign in as the investigator, analyse an item, list its proposals, sign in as the custodian and
approve.
