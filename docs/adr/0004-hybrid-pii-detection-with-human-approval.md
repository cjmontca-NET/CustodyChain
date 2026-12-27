# 0004 — Hybrid PII detection (validators + LLM) with human approval

Status: accepted · Date: 2026-12-27

## Context

Investigators need help spotting personal data to redact and classifying documents. A language model is good at
names and addresses, which have no fixed format, and unreliable at things that have a checksum. It can also be
confidently wrong, and it must never be the one deciding what is redacted in an evidence file.

## Decision

1. **Hybrid detection.** Deterministic validators decide everything that can be validated: DNI/NIE (check letter),
   IBAN (checksum), e-mail, phone. The model adds names and addresses. Validator results are always kept; model
   results are merged and deduplicated. *Don't use an LLM for what a regex can validate.*
2. **Guardrails after the model.** The category must be in the fixed list, numbers are clamped, and every model
   finding is located in the real text, so an offset can never point outside it. Where a model finding overlaps a
   validator finding, the validator wins. A missing or invalid model answer degrades to the validators alone.
3. **The AI only proposes.** Findings are stored as pending proposals. A **Custodian** approves each one; the approval
   is a custody event naming the approver (`Classified`, `RedactionApproved`), and the proposal that triggered it is
   linked.
4. **Redaction by removal into a derived item.** An approved redaction produces a **new evidence item** (own hash, own
   `Registered` event, linked to the original) with the personal data removed rather than covered. The original is
   never modified.
5. **Minimal exposure.** The Analysis API is a separate internal service that receives extracted text only: no file,
   no user, no case. Custody events record counts per PII type, never the text.

## Alternatives considered

| Option | Why not |
|---|---|
| LLM for everything | Fails on checksums, is non-deterministic, and its mistakes would be indistinguishable from correct output. |
| Regex only | Cannot find names or free-form addresses. |
| Auto-apply high-confidence redactions | Contradicts business rule 6: a human always approves. Confidence is information for the approver, not a bypass. |
| Draw black boxes over the text in a PDF | The text stays in the file and can be selected or extracted. Removal produces a copy where it is really gone. |

## Consequences

- Behaviour is testable without a model: validators have exhaustive valid/invalid tests and the agent runs against a
  fake `IChatClient`.
- Approval is all-or-nothing per proposal and there is no explicit *reject* yet (roadmap, "Still open"): adding it
  needs an API and domain change.
- Scanned PDFs and images yield no text and are reported as not analysable (no OCR).
- The model runs locally (Ollama, `qwen3:4b-instruct`), so evidence text never leaves the machine. A larger or
  hosted model would improve names and addresses at the cost of that guarantee.
