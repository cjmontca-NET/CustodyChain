import { HttpClient, HttpEvent, HttpEventType } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable, filter, map } from 'rxjs';
import {
  AnalysisResult,
  ApprovalResult,
  CaseFile,
  CaseFileSummary,
  CustodyEvent,
  EvidenceItem,
  FileVerificationReport,
  InboxProposal,
  Proposal,
  VerificationReport,
} from './models';

/** Progress of an upload (0–100) until the server answers with the created item. */
export type UploadState = { progress: number; item?: undefined } | { progress: 100; item: EvidenceItem };

/** The only place that knows the API's routes. The JWT is added by the HTTP interceptor. */
@Injectable({ providedIn: 'root' })
export class ApiService {
  private readonly http = inject(HttpClient);

  caseFiles() {
    return this.http.get<CaseFileSummary[]>('/api/case-files');
  }

  createCaseFile(title: string) {
    return this.http.post<CaseFile>('/api/case-files', { title });
  }

  caseFile(id: string) {
    return this.http.get<CaseFile>(`/api/case-files/${id}`);
  }

  seal(id: string) {
    return this.http.post<CaseFile>(`/api/case-files/${id}/seal`, null);
  }

  upload(caseFileId: string, file: File): Observable<UploadState> {
    const form = new FormData();
    form.append('file', file, file.name);
    return this.http
      .post<EvidenceItem>(`/api/case-files/${caseFileId}/evidence`, form, { reportProgress: true, observe: 'events' })
      .pipe(
        filter((e) => e.type === HttpEventType.UploadProgress || e.type === HttpEventType.Response),
        map((e: HttpEvent<EvidenceItem>): UploadState => {
          if (e.type === HttpEventType.Response) {
            return { progress: 100, item: e.body! };
          }
          if (e.type === HttpEventType.UploadProgress && e.total) {
            // The bar stops at 99 until the server has finished hashing and storing the file.
            return { progress: Math.min(99, Math.round((100 * e.loaded) / e.total)) };
          }
          return { progress: 0 };
        }),
      );
  }

  evidence(id: string) {
    return this.http.get<EvidenceItem>(`/api/evidence/${id}`);
  }

  custody(id: string) {
    return this.http.get<CustodyEvent[]>(`/api/evidence/${id}/custody`);
  }

  /** Reading the bytes is a custody event (`Downloaded`), so this is an explicit action, never a preview on load. */
  content(id: string) {
    return this.http.get(`/api/evidence/${id}/content`, { responseType: 'blob' });
  }

  transfer(id: string, newCustodian: string) {
    return this.http.post<EvidenceItem>(`/api/evidence/${id}/transfer`, { newCustodian });
  }

  analyze(id: string) {
    return this.http.post<AnalysisResult>(`/api/evidence/${id}/analysis`, null);
  }

  proposals(id: string) {
    return this.http.get<Proposal[]>(`/api/evidence/${id}/proposals`);
  }

  approve(evidenceId: string, proposalId: string) {
    return this.http.post<ApprovalResult>(`/api/evidence/${evidenceId}/proposals/${proposalId}/approve`, null);
  }

  inbox() {
    return this.http.get<InboxProposal[]>('/api/proposals/pending');
  }

  verifyEvidence(id: string) {
    return this.http.get<VerificationReport>(`/api/verify/evidence/${id}`);
  }

  verifyFile(file: File) {
    const form = new FormData();
    form.append('file', file, file.name);
    return this.http.post<FileVerificationReport>('/api/verify/file', form);
  }
}
