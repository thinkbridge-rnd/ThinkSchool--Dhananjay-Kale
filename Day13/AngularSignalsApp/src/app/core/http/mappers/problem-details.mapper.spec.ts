import { HttpErrorResponse, HttpHeaders } from '@angular/common/http';

import { ApiError } from '../models/api-error.model';
import { readProblemDetails, toApiError } from './problem-details.mapper';

function response(status: number, error: unknown = null, statusText = 'Status'): HttpErrorResponse {
  return new HttpErrorResponse({ status, statusText, error, url: '/api/quotes' });
}

describe('toApiError', () => {
  it('stays an HttpErrorResponse and preserves everything from the original', () => {
    const body = { title: 'Not Found', status: 404, traceId: 'trace-1' };
    const original = new HttpErrorResponse({
      status: 404,
      statusText: 'Not Found',
      url: 'http://localhost:4200/api/quotes/999999',
      headers: new HttpHeaders({ 'Content-Type': 'application/problem+json' }),
      error: body,
    });

    const error = toApiError(original);

    expect(error).toBeInstanceOf(ApiError);
    expect(error).toBeInstanceOf(HttpErrorResponse);
    expect(error.status).toBe(404);
    expect(error.statusText).toBe('Not Found');
    expect(error.url).toBe(original.url);
    expect(error.headers.get('Content-Type')).toBe('application/problem+json');
    expect(error.error).toBe(body);
    expect(error.message).toBe(original.message);
    expect(error.traceId).toBe('trace-1');
    expect(error.validationErrors).toBeUndefined();
    expect(error.detail).toBeUndefined();
    expect(error.instance).toBeUndefined();
  });

  it('exposes the validation errors with their original keys and shows their messages', () => {
    const errors = { page: ['Bad page.'], Author: ['Bad author.', 'Too long.'] };
    const error = toApiError(response(400, { errors }));
    expect(error.validationErrors).toEqual(errors);
    expect(error.userMessage).toBe('Bad page. Bad author. Too long.');
  });

  it('exposes detail and instance, but does not show the detail to the user', () => {
    const error = toApiError(response(500, { detail: 'internal detail', instance: '/api/quotes' }));
    expect(error.detail).toBe('internal detail');
    expect(error.instance).toBe('/api/quotes');
    expect(error.traceId).toBeUndefined();
    expect(error.userMessage).not.toContain('internal detail');
  });

  it.each([
    [0, 'Could not reach the Quotes API. Make sure it is running on http://localhost:5029.'],
    [200, 'The Quotes API sent a response that could not be read.'],
    [400, 'The Quotes API did not accept the request.'],
    [401, 'You need to sign in to do that.'],
    [403, 'Your account is not allowed to do that.'],
    [404, 'The requested item was not found.'],
    [429, 'The Quotes API returned 429 Status.'],
    [
      500,
      'The Quotes API returned 500 Status. The server hit an internal error while handling the request.',
    ],
    [
      503,
      'The Quotes API returned 503 Status. The server is temporarily unable to handle the request.',
    ],
  ])('describes HTTP %i without a body', (status, message) => {
    expect(toApiError(response(status)).userMessage).toBe(message);
  });
});

describe('readProblemDetails', () => {
  it.each([
    ['null', null],
    ['text', '<html>Bad gateway</html>'],
    ['a TypeError', new TypeError('Failed to fetch')],
    ['an array', ['x']],
    ['members of the wrong type', { title: 1, status: '400', traceId: {}, errors: 'x' }],
    ['malformed field errors', { errors: { page: 'not an array', size: [1, null], text: [] } }],
  ])('finds nothing in %s', (_, body) => {
    const found = Object.values(readProblemDetails(body)).filter((value) => value !== undefined);
    expect(found).toEqual([]);
  });

  it('keeps the valid field errors next to malformed ones', () => {
    const { errors } = readProblemDetails({ errors: { page: ['Bad page.', 7], size: null } });
    expect(errors).toEqual({ page: ['Bad page.'] });
  });
});
