import { HttpErrorResponse } from '@angular/common/http';
import { problemMessage } from './problem';

const fail = (status: number, error: unknown = null) => new HttpErrorResponse({ status, error });

describe('problemMessage', () => {
  it('prefers the detail of a ProblemDetails body', () => {
    expect(problemMessage(fail(409, { title: 'Conflict', detail: 'This file is already in the case file.' }))).toBe(
      'This file is already in the case file.',
    );
  });

  it('joins validation errors', () => {
    expect(problemMessage(fail(400, { errors: { Title: ['Title is required.'], Other: ['Bad.'] } }))).toBe('Title is required. Bad.');
  });

  it('explains a missing response', () => {
    expect(problemMessage(fail(0))).toContain('cannot be reached');
  });

  it.each([
    [401, 'session has expired'],
    [403, 'role does not allow'],
    [413, 'larger than the server accepts'],
  ])('explains a bare %d', (status, expected) => {
    expect(problemMessage(fail(status))).toContain(expected);
  });

  it('falls back to the status for anything else', () => {
    expect(problemMessage(fail(500))).toBe('The request failed (500).');
  });

  it('copes with errors that are not HTTP errors', () => {
    expect(problemMessage(new Error('boom'))).toBe('Something went wrong.');
  });
});
