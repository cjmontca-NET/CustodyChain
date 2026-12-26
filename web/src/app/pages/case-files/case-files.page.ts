import { DatePipe } from '@angular/common';
import { Component, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Router, RouterLink } from '@angular/router';
import { Roles } from '../../config';
import { ApiService } from '../../core/api.service';
import { AuthService } from '../../core/auth.service';
import { CaseFileSummary } from '../../core/models';
import { problemMessage } from '../../core/problem';

@Component({
  selector: 'app-case-files',
  imports: [DatePipe, FormsModule, RouterLink],
  templateUrl: './case-files.page.html',
})
export class CaseFilesPage {
  private readonly api = inject(ApiService);
  private readonly router = inject(Router);

  protected readonly canCreate = inject(AuthService).hasRole(Roles.Investigator);
  protected readonly caseFiles = signal<CaseFileSummary[] | null>(null);
  protected readonly error = signal<string | null>(null);
  protected readonly creating = signal(false);
  protected title = '';

  constructor() {
    this.api.caseFiles().subscribe({
      next: (list) => this.caseFiles.set(list),
      error: (e) => this.error.set(problemMessage(e)),
    });
  }

  protected create(): void {
    const title = this.title.trim();
    if (!title) {
      return;
    }
    this.creating.set(true);
    this.error.set(null);
    this.api.createCaseFile(title).subscribe({
      next: (created) => this.router.navigate(['/case-files', created.id]),
      error: (e) => {
        this.error.set(problemMessage(e));
        this.creating.set(false);
      },
    });
  }
}
