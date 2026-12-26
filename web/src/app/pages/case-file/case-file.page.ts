import { DatePipe } from '@angular/common';
import { Component, computed, effect, inject, input, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { Roles } from '../../config';
import { ApiService } from '../../core/api.service';
import { AuthService } from '../../core/auth.service';
import { CaseFile } from '../../core/models';
import { problemMessage } from '../../core/problem';
import { formatBytes, shorten } from '../../shared/format';

@Component({
  selector: 'app-case-file',
  imports: [DatePipe, RouterLink],
  templateUrl: './case-file.page.html',
})
export class CaseFilePage {
  private readonly api = inject(ApiService);
  private readonly auth = inject(AuthService);

  /** Bound from the route (`withComponentInputBinding`). */
  readonly id = input.required<string>();

  protected readonly caseFile = signal<CaseFile | null>(null);
  protected readonly error = signal<string | null>(null);
  protected readonly notice = signal<string | null>(null);
  protected readonly upload = signal<{ name: string; progress: number } | null>(null);
  protected readonly dragging = signal(false);

  private readonly isInvestigator = this.auth.hasRole(Roles.Investigator);
  protected readonly canSeal = this.auth.hasRole(Roles.Custodian);
  protected readonly isOpen = computed(() => this.caseFile()?.status === 'Open');
  protected readonly canUpload = computed(() => this.isInvestigator() && this.isOpen());

  protected readonly formatBytes = formatBytes;
  protected readonly shorten = shorten;

  constructor() {
    effect(() => this.load(this.id()));
  }

  private load(id: string): void {
    this.api.caseFile(id).subscribe({
      next: (c) => this.caseFile.set(c),
      error: (e) => this.error.set(problemMessage(e)),
    });
  }

  protected onPick(event: Event): void {
    const input = event.target as HTMLInputElement;
    const files = Array.from(input.files ?? []);
    input.value = '';
    this.uploadAll(files);
  }

  protected onDrop(event: DragEvent): void {
    event.preventDefault();
    this.dragging.set(false);
    if (this.canUpload()) {
      this.uploadAll(Array.from(event.dataTransfer?.files ?? []));
    }
  }

  protected onDragOver(event: DragEvent): void {
    event.preventDefault();
    this.dragging.set(this.canUpload());
  }

  /** Files go up one at a time, so the progress bar and any error always refer to a single file. */
  private async uploadAll(files: File[]): Promise<void> {
    this.error.set(null);
    this.notice.set(null);
    for (const file of files) {
      this.upload.set({ name: file.name, progress: 0 });
      const ok = await new Promise<boolean>((resolve) =>
        this.api.upload(this.id(), file).subscribe({
          next: (state) => {
            this.upload.set({ name: file.name, progress: state.progress });
            if (state.item) {
              this.notice.set(`${file.name} registered. SHA-256 ${shorten(state.item.sha256)} (calculated by the server).`);
            }
          },
          error: (e) => {
            // 409: the same bytes are already in this case file. The message says so.
            this.error.set(`${file.name}: ${problemMessage(e)}`);
            resolve(false);
          },
          complete: () => resolve(true),
        }),
      );
      if (!ok) {
        break;
      }
    }
    this.upload.set(null);
    this.load(this.id());
  }

  protected seal(): void {
    if (!confirm('Seal this case file? It will accept no more evidence or redactions. This cannot be undone.')) {
      return;
    }
    this.error.set(null);
    this.api.seal(this.id()).subscribe({
      next: (c) => this.load(c.id),
      error: (e) => this.error.set(problemMessage(e)),
    });
  }
}
