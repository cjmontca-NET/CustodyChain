import { HttpErrorResponse } from '@angular/common/http';
import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { of, throwError } from 'rxjs';
import { ApiService } from '../../core/api.service';
import { AuthService } from '../../core/auth.service';
import { InboxProposal } from '../../core/models';
import { InboxPage } from './inbox.page';

const row: InboxProposal = {
  fileName: 'acta.txt',
  caseReference: 'CF-2027-000001',
  caseTitle: 'Warehouse inspection',
  caseFileId: 'case',
  proposal: {
    id: 'p1', evidenceItemId: 'e1', kind: 'Classification', status: 'Pending', confidence: 0.9,
    proposedBy: 'investigator', proposedAt: '2027-03-03T10:00:00Z', decidedBy: null, decidedAt: null,
    resultEvidenceItemId: null, details: { category: 'Report', summary: null },
  },
};

function setup(api: Partial<ApiService>, canApprove: boolean) {
  TestBed.configureTestingModule({
    imports: [InboxPage],
    providers: [
      provideRouter([]),
      { provide: ApiService, useValue: api },
      { provide: AuthService, useValue: { hasRole: () => signal(canApprove) } },
    ],
  });
  const fixture = TestBed.createComponent(InboxPage);
  fixture.detectChanges();
  return fixture;
}

const html = (f: { nativeElement: unknown }) => f.nativeElement as HTMLElement;

describe('InboxPage', () => {
  it('says so when nothing is waiting', () => {
    const fixture = setup({ inbox: () => of([]) }, true);
    expect(html(fixture).textContent).toContain('Nothing is waiting for a decision.');
  });

  it('lists the proposal with its file and case', () => {
    const fixture = setup({ inbox: () => of([row]) }, true);
    const text = html(fixture).textContent!;
    expect(text).toContain('acta.txt');
    expect(text).toContain('CF-2027-000001');
    expect(text).toContain('Warehouse inspection');
  });

  it('only offers Approve to a Custodian', () => {
    expect(html(setup({ inbox: () => of([row]) }, true)).querySelector('button')?.textContent).toContain('Approve');
    TestBed.resetTestingModule();
    expect(html(setup({ inbox: () => of([row]) }, false)).querySelector('button')).toBeNull();
  });

  it('approves, tells the user and reloads the queue', () => {
    const inbox = vi.fn().mockReturnValueOnce(of([row])).mockReturnValueOnce(of([]));
    const approve = vi.fn().mockReturnValue(of({ proposal: row.proposal, item: {}, derivedItem: null }));
    const fixture = setup({ inbox, approve }, true);

    html(fixture).querySelector('button')!.click();
    fixture.detectChanges();

    expect(approve).toHaveBeenCalledWith('e1', 'p1');
    expect(inbox).toHaveBeenCalledTimes(2);
    expect(html(fixture).textContent).toContain('Classification of acta.txt approved.');
    expect(html(fixture).textContent).toContain('Nothing is waiting');
  });

  it('shows the conflict and reloads when someone decided first', () => {
    const inbox = vi.fn().mockReturnValue(of([row]));
    const conflict = new HttpErrorResponse({ status: 409, error: { detail: 'The proposal is no longer pending.' } });
    const fixture = setup({ inbox, approve: () => throwError(() => conflict) }, true);

    html(fixture).querySelector('button')!.click();
    fixture.detectChanges();

    expect(html(fixture).textContent).toContain('The proposal is no longer pending.');
    expect(inbox).toHaveBeenCalledTimes(2);
  });
});
