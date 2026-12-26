import { HttpErrorResponse } from '@angular/common/http';
import { ProblemDetails } from './models';

/** Turns an API failure (RFC 9457 ProblemDetails, or no response at all) into one readable sentence. */
export function problemMessage(error: unknown): string {
  if (!(error instanceof HttpErrorResponse)) {
    return 'Something went wrong.';
  }
  if (error.status === 0) {
    return 'The server cannot be reached.';
  }
  const problem = error.error as ProblemDetails | null;
  if (problem?.errors) {
    return Object.values(problem.errors).flat().join(' ');
  }
  if (problem?.detail) {
    return problem.detail;
  }
  switch (error.status) {
    case 401:
      return 'Your session has expired. Sign in again.';
    case 403:
      return 'Your role does not allow this action.';
    case 413:
      return 'The file is larger than the server accepts.';
    default:
      return problem?.title ?? `The request failed (${error.status}).`;
  }
}
