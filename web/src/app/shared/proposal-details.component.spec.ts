import { TestBed } from '@angular/core/testing';
import { Proposal } from '../core/models';
import { ProposalDetailsComponent } from './proposal-details.component';

const base: Proposal = {
  id: 'p1',
  evidenceItemId: 'e1',
  kind: 'Redaction',
  status: 'Pending',
  confidence: 0.8,
  proposedBy: 'investigator',
  proposedAt: '2027-03-03T10:00:00Z',
  decidedBy: null,
  decidedAt: null,
  resultEvidenceItemId: null,
  details: {},
};

function render(proposal: Proposal): HTMLElement {
  const fixture = TestBed.createComponent(ProposalDetailsComponent);
  fixture.componentRef.setInput('proposal', proposal);
  fixture.detectChanges();
  return fixture.nativeElement as HTMLElement;
}

describe('ProposalDetailsComponent', () => {
  it('counts the spans of a redaction by kind and never shows text', () => {
    const el = render({
      ...base,
      details: {
        spans: [
          { type: 'DniNie', start: 10, length: 9, confidence: 0.99, source: 'Rule' },
          { type: 'Name', start: 40, length: 12, confidence: 0.8, source: 'Model' },
          { type: 'Name', start: 80, length: 10, confidence: 0.8, source: 'Model' },
        ],
      },
    });

    expect(el.textContent).toContain('3 spans to remove');
    expect(el.textContent).toContain('Name × 2');
    expect(el.textContent).toContain('DniNie × 1');
    expect(el.textContent).toContain('80%');
  });

  it('uses the singular for one span', () => {
    const el = render({ ...base, details: { spans: [{ type: 'Iban', start: 1, length: 24, confidence: 0.99, source: 'Rule' }] } });
    expect(el.textContent).toContain('1 span to remove');
  });

  it('shows the category and summary of a classification', () => {
    const el = render({ ...base, kind: 'Classification', confidence: 0.95, details: { category: 'Report', summary: 'Un acta de inspección.' } });
    expect(el.textContent).toContain('Report');
    expect(el.textContent).toContain('Un acta de inspección.');
    expect(el.textContent).toContain('95%');
  });
});
