import { Component, computed, effect, inject, input, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Router, RouterLink } from '@angular/router';
import { ApiService } from '../../core/api.service';
import { EventAnchorCheck, FileVerificationReport, VerificationReport, VerificationStatus } from '../../core/models';
import { problemMessage } from '../../core/problem';
import { shorten } from '../../shared/format';

/**
 * Public page: anyone can check an item or a file without an account and without trusting the operator.
 * The report shows what was recomputed, and the Merkle proof that ties each event to a root read from the contract.
 */
@Component({
  selector: 'app-verify',
  imports: [FormsModule, RouterLink],
  templateUrl: './verify.page.html',
})
export class VerifyPage {
  private readonly api = inject(ApiService);
  private readonly router = inject(Router);

  /** Optional route parameter: `/verify/:id` checks that item straight away. */
  readonly id = input<string>();

  protected readonly report = signal<VerificationReport | null>(null);
  protected readonly fileReport = signal<FileVerificationReport | null>(null);
  protected readonly error = signal<string | null>(null);
  protected readonly busy = signal(false);
  protected readonly dragging = signal(false);
  protected evidenceId = '';

  protected readonly shorten = shorten;
  protected readonly anchored = computed(() => this.report()?.events.filter((e) => e.state === 'Anchored').length ?? 0);

  constructor() {
    effect(() => {
      const id = this.id();
      if (id) {
        this.evidenceId = id;
        this.check(id);
      }
    });
  }

  protected submitId(): void {
    const id = this.evidenceId.trim();
    if (id) {
      this.router.navigate(['/verify', id]);
    }
  }

  private check(id: string): void {
    this.begin();
    this.api.verifyEvidence(id).subscribe({
      next: (r) => this.finish(() => this.report.set(r)),
      error: (e) => this.fail(e),
    });
  }

  protected onFile(event: Event): void {
    const input = event.target as HTMLInputElement;
    const file = input.files?.[0];
    input.value = '';
    if (file) {
      this.checkFile(file);
    }
  }

  protected onDrop(event: DragEvent): void {
    event.preventDefault();
    this.dragging.set(false);
    const file = event.dataTransfer?.files[0];
    if (file) {
      this.checkFile(file);
    }
  }

  protected onDragOver(event: DragEvent): void {
    event.preventDefault();
    this.dragging.set(true);
  }

  private checkFile(file: File): void {
    this.begin();
    this.api.verifyFile(file).subscribe({
      next: (r) => this.finish(() => this.fileReport.set(r)),
      error: (e) => this.fail(e),
    });
  }

  private begin(): void {
    this.busy.set(true);
    this.error.set(null);
    this.report.set(null);
    this.fileReport.set(null);
  }

  private finish(apply: () => void): void {
    apply();
    this.busy.set(false);
  }

  private fail(e: unknown): void {
    this.error.set(problemMessage(e));
    this.busy.set(false);
  }

  protected badge(status: VerificationStatus | EventAnchorCheck['state']): string {
    switch (status) {
      case 'Verified':
      case 'Anchored':
        return 'badge-ok';
      case 'NotYetAnchored':
        return 'badge-warn';
      default:
        return 'badge-bad';
    }
  }

  protected label(status: VerificationStatus | EventAnchorCheck['state']): string {
    return status === 'NotYetAnchored' ? 'Not yet anchored' : status;
  }
}
