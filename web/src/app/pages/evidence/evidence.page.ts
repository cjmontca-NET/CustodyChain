import { DatePipe } from '@angular/common';
import { Component, computed, effect, inject, input, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Observable } from 'rxjs';
import { RouterLink } from '@angular/router';
import { Roles } from '../../config';
import { ApiService } from '../../core/api.service';
import { AuthService } from '../../core/auth.service';
import { CustodyEvent, EvidenceItem, Proposal } from '../../core/models';
import { problemMessage } from '../../core/problem';
import { formatBytes, shorten } from '../../shared/format';
import { ProposalDetailsComponent } from '../../shared/proposal-details.component';

@Component({
  selector: 'app-evidence',
  imports: [DatePipe, FormsModule, RouterLink, ProposalDetailsComponent],
  templateUrl: './evidence.page.html',
})
export class EvidencePage {
  private readonly api = inject(ApiService);
  private readonly auth = inject(AuthService);

  readonly id = input.required<string>();

  protected readonly item = signal<EvidenceItem | null>(null);
  protected readonly events = signal<CustodyEvent[] | null>(null);
  protected readonly proposals = signal<Proposal[]>([]);
  protected readonly error = signal<string | null>(null);
  protected readonly notice = signal<string | null>(null);
  protected readonly busy = signal<string | null>(null);
  protected newCustodian = '';

  private readonly isInvestigator = this.auth.hasRole(Roles.Investigator);
  protected readonly isCustodian = this.auth.hasRole(Roles.Custodian);
  protected readonly canRead = this.auth.hasRole(Roles.Investigator, Roles.Custodian);
  protected readonly canAnalyze = this.isInvestigator;
  protected readonly pending = computed(() => this.proposals().filter((p) => p.status === 'Pending'));
  protected readonly decided = computed(() => this.proposals().filter((p) => p.status !== 'Pending'));

  protected readonly formatBytes = formatBytes;
  protected readonly shorten = shorten;

  constructor() {
    effect(() => this.load(this.id()));
  }

  private load(id: string): void {
    this.error.set(null);
    this.api.evidence(id).subscribe({
      next: (i) => this.item.set(i),
      error: (e) => this.error.set(problemMessage(e)),
    });
    this.api.custody(id).subscribe({
      next: (list) => this.events.set(list),
      error: (e) => this.error.set(problemMessage(e)),
    });
    this.api.proposals(id).subscribe({
      next: (list) => this.proposals.set(list),
      error: (e) => this.error.set(problemMessage(e)),
    });
  }

  protected download(): void {
    const item = this.item();
    if (!item) {
      return;
    }
    this.run('download', this.api.content(item.id), (blob) => {
      const url = URL.createObjectURL(blob);
      const link = document.createElement('a');
      link.href = url;
      link.download = item.originalFileName;
      link.click();
      URL.revokeObjectURL(url);
      this.notice.set('Downloaded. The read was recorded in the custody log.');
    });
  }

  protected analyze(): void {
    this.notice.set(null);
    this.run('analyze', this.api.analyze(this.id()), (result) => {
      this.notice.set(
        result.modelUsed
          ? `The AI proposed ${result.proposals.length} change(s). Nothing is applied until a Custodian approves.`
          : `The language model did not answer, so only the rule-based checks ran (${result.piiFindings} finding(s)).`,
      );
    });
  }

  protected approve(proposal: Proposal): void {
    this.notice.set(null);
    this.run('approve-' + proposal.id, this.api.approve(this.id(), proposal.id), (result) => {
      this.notice.set(
        result.derivedItem
          ? `Approved. A redacted copy was registered as ${result.derivedItem.originalFileName}.`
          : 'Approved. The classification now applies.',
      );
    });
  }

  protected transfer(): void {
    const to = this.newCustodian.trim();
    if (!to) {
      return;
    }
    this.notice.set(null);
    this.run('transfer', this.api.transfer(this.id(), to), () => {
      this.newCustodian = '';
      this.notice.set(`Custody transferred to ${to}.`);
    });
  }

  /** Runs one action, shows its failure, and reloads everything on success so the page never shows stale state. */
  private run<T>(name: string, call: Observable<T>, onDone: (value: T) => void): void {
    this.busy.set(name);
    this.error.set(null);
    call.subscribe({
      next: (value) => {
        onDone(value);
        this.busy.set(null);
        this.load(this.id());
      },
      error: (e) => {
        this.error.set(problemMessage(e));
        this.busy.set(null);
      },
    });
  }

  protected detailPairs(event: CustodyEvent): [string, string][] {
    return Object.entries(event.details);
  }
}
