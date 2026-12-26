import { DatePipe } from '@angular/common';
import { Component, inject, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { Roles } from '../../config';
import { ApiService } from '../../core/api.service';
import { AuthService } from '../../core/auth.service';
import { InboxProposal } from '../../core/models';
import { problemMessage } from '../../core/problem';
import { ProposalDetailsComponent } from '../../shared/proposal-details.component';

/** The Custodian's work queue: every AI proposal still waiting for a human decision, across all case files. */
@Component({
  selector: 'app-inbox',
  imports: [DatePipe, RouterLink, ProposalDetailsComponent],
  templateUrl: './inbox.page.html',
})
export class InboxPage {
  private readonly api = inject(ApiService);

  protected readonly canApprove = inject(AuthService).hasRole(Roles.Custodian);
  protected readonly rows = signal<InboxProposal[] | null>(null);
  protected readonly error = signal<string | null>(null);
  protected readonly notice = signal<string | null>(null);
  protected readonly approving = signal<string | null>(null);

  constructor() {
    this.load();
  }

  private load(): void {
    this.api.inbox().subscribe({
      next: (list) => this.rows.set(list),
      error: (e) => this.error.set(problemMessage(e)),
    });
  }

  protected approve(row: InboxProposal): void {
    this.approving.set(row.proposal.id);
    this.error.set(null);
    this.notice.set(null);
    this.api.approve(row.proposal.evidenceItemId, row.proposal.id).subscribe({
      next: (result) => {
        this.notice.set(
          result.derivedItem
            ? `Redaction of ${row.fileName} approved. The redacted copy is a new item with its own hash.`
            : `Classification of ${row.fileName} approved.`,
        );
        this.approving.set(null);
        this.load();
      },
      error: (e) => {
        // 409: someone else decided first, or the document changed. Reload so the queue is truthful.
        this.error.set(problemMessage(e));
        this.approving.set(null);
        this.load();
      },
    });
  }
}
