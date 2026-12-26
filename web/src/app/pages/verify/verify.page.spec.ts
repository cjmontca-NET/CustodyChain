import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { of, throwError } from 'rxjs';
import { HttpErrorResponse } from '@angular/common/http';
import { ApiService } from '../../core/api.service';
import { VerificationReport } from '../../core/models';
import { VerifyPage } from './verify.page';

const report = (status: VerificationReport['status']): VerificationReport => ({
  evidenceItemId: 'abc',
  caseFileId: 'case',
  status,
  file: { storedSha256: '0x' + 'a'.repeat(64), recomputedSha256: '0x' + 'a'.repeat(64), matches: true, problem: null },
  chain: { isValid: true, fromSequence: 3, eventsChecked: 2, firstInvalidSequence: null, reason: null },
  events: [
    {
      sequence: 3,
      eventId: 'e3',
      action: 'Registered',
      eventHash: 'h3',
      state: 'Anchored',
      problem: null,
      merkle: {
        batchId: 7, chainId: 31337, contractAddress: '0xC0', txHash: '0xTX', blockNumber: 12, leaf: '0xL',
        proof: ['0x1', '0x2'], computedRoot: '0xR', onChainRoot: '0xR', valid: true,
      },
    },
    { sequence: 4, eventId: 'e4', action: 'Viewed', eventHash: 'h4', state: 'NotYetAnchored', merkle: null, problem: null },
  ],
  summary: 'Everything checks out.',
});

function setup(api: Partial<ApiService>, id?: string) {
  TestBed.configureTestingModule({
    imports: [VerifyPage],
    providers: [provideRouter([]), { provide: ApiService, useValue: api }],
  });
  const fixture = TestBed.createComponent(VerifyPage);
  if (id) {
    fixture.componentRef.setInput('id', id);
  }
  fixture.detectChanges();
  return fixture;
}

describe('VerifyPage', () => {
  it('needs no id to render the form', () => {
    const el = setup({}).nativeElement as HTMLElement;
    expect(el.querySelector('h1')?.textContent).toContain('Verify evidence');
  });

  it('checks the item of the route and shows status, chain and proof', async () => {
    const verifyEvidence = vi.fn().mockReturnValue(of(report('NotYetAnchored')));
    const fixture = setup({ verifyEvidence }, 'abc');
    await fixture.whenStable();
    fixture.detectChanges();

    const text = (fixture.nativeElement as HTMLElement).textContent!;
    expect(verifyEvidence).toHaveBeenCalledWith('abc');
    expect(text).toContain('Not yet anchored');
    expect(text).toContain('1 of 2 events anchored');
    expect(text).toContain('intact');
    expect(text).toContain('Batch 7');
    expect(text).toContain('proof of 2 hashes');
  });

  it('shows Tampered with the reason the chain broke', async () => {
    const tampered = report('Tampered');
    tampered.chain = { isValid: false, fromSequence: 3, eventsChecked: 1, firstInvalidSequence: 4, reason: 'HashMismatch' };
    const fixture = setup({ verifyEvidence: () => of(tampered) }, 'abc');
    await fixture.whenStable();
    fixture.detectChanges();

    const text = (fixture.nativeElement as HTMLElement).textContent!;
    expect(text).toContain('Tampered');
    expect(text).toContain('broken');
    expect(text).toContain('HashMismatch at #4');
  });

  it('shows the API problem when the item does not exist', async () => {
    const notFound = new HttpErrorResponse({ status: 404, error: { detail: 'Evidence item abc was not found.' } });
    const fixture = setup({ verifyEvidence: () => throwError(() => notFound) }, 'abc');
    await fixture.whenStable();
    fixture.detectChanges();

    expect((fixture.nativeElement as HTMLElement).textContent).toContain('Evidence item abc was not found.');
  });
});
