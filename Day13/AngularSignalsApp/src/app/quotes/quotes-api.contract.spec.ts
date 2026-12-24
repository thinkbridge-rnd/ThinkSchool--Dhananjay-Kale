import { HttpClient, HttpErrorResponse, provideHttpClient, withFetch } from '@angular/common/http';
import { TestBed } from '@angular/core/testing';
import { firstValueFrom } from 'rxjs';

import { QuotesApiService } from './quotes-api.service';

/**
 * Characterizes how the client handles the Quotes API's real responses. The bodies below were
 * copied from `curl -i` against http://localhost:5029; they do not call a live backend.
 *
 * `fetch` is stubbed instead of using HttpTestingController so that the raw JSON and its content
 * type go through Angular's own response parsing, as they do in the app (`withFetch()`).
 */
const JSON_TYPE = 'application/json; charset=utf-8';
const PROBLEM_TYPE = 'application/problem+json';

const PAGE_BODY =
  '{"items":[' +
  [1, 2, 3, 4, 5]
    .map(
      (id) =>
        `{"id":${id},"author":"Seneca","text":"Luck is what happens when preparation meets opportunity."}`,
    )
    .join(',') +
  '],"page":1,"size":5,"totalCount":36}';

const INVALID_PAGE_BODY =
  '{"type":"https://tools.ietf.org/html/rfc9110#section-15.5.1","title":"One or more validation errors occurred.","status":400,"errors":{"page":["Page must be greater than zero."]},"traceId":"00-a671479854c61bc0382107c7aabbeb41-a38ec440d7e2ac16-03"}';

const NOT_FOUND_BODY =
  '{"type":"https://tools.ietf.org/html/rfc9110#section-15.5.5","title":"Not Found","status":404,"traceId":"00-af509fd7bcf8357ab39e3f27d46eaf9d-1d3fd54e44c50fea-03"}';

const UNAUTHORIZED_BODY =
  '{"type":"https://tools.ietf.org/html/rfc9110#section-15.5.2","title":"Unauthorized","status":401,"traceId":"00-362aa2da2faa4511d9a880b4b69f6ab1-8be1285813fbaf7b-03"}';

const SERVER_ERROR_BODY =
  '{"title":"An unexpected error occurred.","status":500,"detail":"An internal server error occurred.","instance":"/api/quotes"}';

describe('Quotes API contract', () => {
  let service: QuotesApiService;
  const fetchStub = vi.fn<typeof fetch>();

  function respond(body: string, status: number, statusText: string, contentType: string): void {
    fetchStub.mockResolvedValueOnce(
      new Response(body, { status, statusText, headers: { 'Content-Type': contentType } }),
    );
  }

  /** The URL of the only request sent, relative to the origin. */
  function requestedUrl(): string {
    expect(fetchStub).toHaveBeenCalledTimes(1);
    const { pathname, search } = new URL(String(fetchStub.mock.calls[0][0]), location.origin);
    return pathname + search;
  }

  async function failureOf(request: Promise<unknown>): Promise<HttpErrorResponse> {
    const error: unknown = await request.then(
      () => undefined,
      (e: unknown) => e,
    );
    expect(error).toBeInstanceOf(HttpErrorResponse);
    return error as HttpErrorResponse;
  }

  beforeEach(() => {
    fetchStub.mockReset();
    vi.stubGlobal('fetch', fetchStub);
    TestBed.configureTestingModule({ providers: [provideHttpClient(withFetch())] });
    service = TestBed.inject(QuotesApiService);
  });

  afterEach(() => vi.unstubAllGlobals());

  it('200: returns the page metadata and five quotes with id, author and text', async () => {
    respond(PAGE_BODY, 200, 'OK', JSON_TYPE);

    const page = await firstValueFrom(service.getQuotes(1, 5));

    expect(requestedUrl()).toBe('/api/quotes?page=1&size=5');
    expect(Object.keys(page).sort()).toEqual(['items', 'page', 'size', 'totalCount']);
    expect(page).toMatchObject({ page: 1, size: 5, totalCount: 36 });
    expect(page.items.map((quote) => quote.id)).toEqual([1, 2, 3, 4, 5]);
    for (const quote of page.items) {
      expect(quote).toEqual({
        id: expect.any(Number),
        author: expect.any(String),
        text: expect.any(String),
      });
    }
  });

  it('200: getQuotes(0, 5) clamps the outgoing page to 1', async () => {
    respond(PAGE_BODY, 200, 'OK', JSON_TYPE);

    const page = await firstValueFrom(service.getQuotes(0, 5));

    expect(requestedUrl()).toBe('/api/quotes?page=1&size=5');
    expect(page.page).toBe(1);
  });

  it('400: exposes the ValidationProblemDetails with errors.page and no detail', async () => {
    respond(INVALID_PAGE_BODY, 400, 'Bad Request', PROBLEM_TYPE);

    // Sent with HttpClient because QuotesApiService clamps page 0 to 1 and so never triggers this 400.
    const http = TestBed.inject(HttpClient);
    const error = await failureOf(
      firstValueFrom(http.get('/api/quotes', { params: { page: 0, size: 5 } })),
    );

    expect(requestedUrl()).toBe('/api/quotes?page=0&size=5');
    expect(error.status).toBe(400);
    expect(error.headers.get('Content-Type')).toBe(PROBLEM_TYPE);
    expect(error.error).toEqual({
      type: 'https://tools.ietf.org/html/rfc9110#section-15.5.1',
      title: 'One or more validation errors occurred.',
      status: 400,
      errors: { page: ['Page must be greater than zero.'] },
      traceId: expect.any(String),
    });
  });

  it('404: exposes the ProblemDetails, which has neither detail nor errors', async () => {
    respond(NOT_FOUND_BODY, 404, 'Not Found', PROBLEM_TYPE);

    const error = await failureOf(firstValueFrom(service.getQuoteById(999999)));

    expect(requestedUrl()).toBe('/api/quotes/999999');
    expect(error.status).toBe(404);
    expect(error.headers.get('Content-Type')).toBe(PROBLEM_TYPE);
    expect(error.error).toEqual({
      type: 'https://tools.ietf.org/html/rfc9110#section-15.5.5',
      title: 'Not Found',
      status: 404,
      traceId: expect.any(String),
    });
  });

  it('401: exposes the ProblemDetails of an unauthenticated create', async () => {
    respond(UNAUTHORIZED_BODY, 401, 'Unauthorized', PROBLEM_TYPE);

    const error = await failureOf(firstValueFrom(service.createQuote({ author: '', text: '' })));

    expect(requestedUrl()).toBe('/api/quotes');
    expect(error.status).toBe(401);
    expect(error.headers.get('Content-Type')).toBe(PROBLEM_TYPE);
    expect(error.error).toEqual({
      type: 'https://tools.ietf.org/html/rfc9110#section-15.5.2',
      title: 'Unauthorized',
      status: 401,
      traceId: expect.any(String),
    });
  });

  it('500: exposes the ProblemDetails, which has a detail but no type, errors or traceId', async () => {
    respond(SERVER_ERROR_BODY, 500, 'Internal Server Error', PROBLEM_TYPE);

    const error = await failureOf(firstValueFrom(service.getQuotes(1, 5)));

    expect(error.status).toBe(500);
    expect(error.headers.get('Content-Type')).toBe(PROBLEM_TYPE);
    expect(error.error).toEqual({
      title: 'An unexpected error occurred.',
      status: 500,
      detail: 'An internal server error occurred.',
      instance: '/api/quotes',
    });
  });
});
