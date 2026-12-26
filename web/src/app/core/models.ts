// Mirrors the JSON of the Evidence API (camelCase, enums as strings).

export interface CaseFileSummary {
  id: string;
  reference: string;
  title: string;
  status: 'Open' | 'Sealed' | 'Archived';
  createdBy: string;
  createdAt: string;
  itemCount: number;
}

export interface EvidenceItem {
  id: string;
  caseFileId: string;
  originalFileName: string;
  contentType: string;
  sizeBytes: number;
  sha256: string;
  uploadedBy: string;
  currentCustodian: string;
  uploadedAt: string;
  classification: string | null;
  tags: string[];
  redactionStatus: string;
  derivedFromId: string | null;
}

export interface CaseFile extends Omit<CaseFileSummary, 'itemCount'> {
  items: EvidenceItem[];
}

export interface CustodyEvent {
  sequence: number;
  id: string;
  caseFileId: string;
  evidenceItemId: string | null;
  actor: string;
  action: string;
  occurredAt: string;
  details: Record<string, string>;
  previousHash: string;
  hash: string;
}

export interface RedactionSpan {
  type: string;
  start: number;
  length: number;
  confidence: number;
  source: string;
}

export interface Proposal {
  id: string;
  evidenceItemId: string;
  kind: 'Classification' | 'Redaction';
  status: 'Pending' | 'Approved' | 'Superseded';
  confidence: number;
  proposedBy: string;
  proposedAt: string;
  decidedBy: string | null;
  decidedAt: string | null;
  resultEvidenceItemId: string | null;
  /** Classification: `{category, summary}`. Redaction: `{textSha256, spans}` (offsets only, never the text). */
  details: { category?: string; summary?: string | null; spans?: RedactionSpan[] };
}

export interface InboxProposal {
  proposal: Proposal;
  fileName: string;
  caseReference: string;
  caseTitle: string;
  caseFileId: string;
}

export interface AnalysisResult {
  modelUsed: boolean;
  category: string | null;
  summary: string | null;
  confidence: number;
  piiFindings: number;
  proposals: Proposal[];
}

export interface ApprovalResult {
  proposal: Proposal;
  item: EvidenceItem;
  derivedItem: EvidenceItem | null;
}

export type VerificationStatus = 'Verified' | 'Tampered' | 'NotYetAnchored';

export interface MerkleProof {
  batchId: number;
  chainId: number;
  contractAddress: string;
  txHash: string;
  blockNumber: number;
  leaf: string;
  proof: string[];
  computedRoot: string;
  onChainRoot: string;
  valid: boolean;
  /** Block explorer pages; null on chains without a public explorer (local Anvil). */
  contractUrl: string | null;
  transactionUrl: string | null;
}

export interface EventAnchorCheck {
  sequence: number;
  eventId: string;
  action: string;
  eventHash: string;
  state: 'Anchored' | 'NotYetAnchored' | 'Tampered';
  merkle: MerkleProof | null;
  problem: string | null;
}

export interface VerificationReport {
  evidenceItemId: string;
  caseFileId: string;
  status: VerificationStatus;
  file: { storedSha256: string; recomputedSha256: string | null; matches: boolean; problem: string | null };
  chain: { isValid: boolean; fromSequence: number; eventsChecked: number; firstInvalidSequence: number | null; reason: string | null };
  events: EventAnchorCheck[];
  summary: string;
}

export interface FileVerificationReport {
  sha256: string;
  registered: boolean;
  status: VerificationStatus | null;
  matches: VerificationReport[];
}

export interface ProblemDetails {
  title?: string;
  detail?: string;
  status?: number;
  errors?: Record<string, string[]>;
}
