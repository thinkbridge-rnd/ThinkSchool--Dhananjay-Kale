import {
  HttpClient,
  HttpErrorResponse,
  provideHttpClient,
  withInterceptors,
} from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { Subscription } from 'rxjs';

import { retryInterceptor } from './retry.interceptor';

const URL = '/api/quotes';

describe('retryInterceptor', () => {
  let http: HttpTestingController;
  let outcome: { value?: unknown; error?: HttpErrorResponse };

  function send(method = 'GET'): Subscription {
    outcome = {};
    return TestBed.inject(HttpClient)
      .request(method, URL)
      .subscribe({
        next: (value) => (outcome.value = value),
        error: (error: HttpErrorResponse) => (outcome.error = error),
      });
  }

  function fail(status: number): void {
    const req = http.expectOne(URL);
    if (status === 0) {
      req.error(new ProgressEvent('error'));
    } else {
      req.flush(null, { status, statusText: 'Error' });
    }
  }

  /** Proves that the next attempt is sent after exactly `ms`, not before. */
  function expectRetryAfter(ms: number): void {
    vi.advanceTimersByTime(ms - 1);
    http.expectNone(URL);
    expect(outcome).toEqual({});
    vi.advanceTimersByTime(1);
  }

  function expectNoMoreRequests(): void {
    vi.advanceTimersByTime(60_000);
    http.expectNone(URL);
  }

  beforeEach(() => {
    vi.useFakeTimers();
    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(withInterceptors([retryInterceptor])),
        provideHttpClientTesting(),
      ],
    });
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => vi.useRealTimers());

  it('sends a successful request once', () => {
    send();
    http.expectOne(URL).flush('ok');
    expect(outcome).toEqual({ value: 'ok' });
    expectNoMoreRequests();
  });

  it.each([0, 502, 503, 504])('recovers when the first retry after %i succeeds', (status) => {
    send();
    fail(status);
    expectRetryAfter(300);
    http.expectOne(URL).flush('ok');
    expect(outcome).toEqual({ value: 'ok' });
    expectNoMoreRequests();
  });

  it('waits 300 ms, then 600 ms, then gives up with the last error', () => {
    send();
    fail(503);
    expectRetryAfter(300);
    fail(0);
    expectRetryAfter(600);
    fail(504);
    expect(outcome.error?.status).toBe(504);
    expectNoMoreRequests();
  });

  it('stops when a retry fails with a non-transient error', () => {
    send();
    fail(503);
    expectRetryAfter(300);
    fail(404);
    expect(outcome.error?.status).toBe(404);
    expectNoMoreRequests();
  });

  it.each([400, 401, 403, 404, 408, 429, 500, 501])('does not retry HTTP %i', (status) => {
    send();
    fail(status);
    expect(outcome.error?.status).toBe(status);
    expectNoMoreRequests();
  });

  it.each(
    ['POST', 'PUT', 'PATCH', 'DELETE'].flatMap((method) =>
      [0, 502, 503, 504].map((status) => [method, status] as const),
    ),
  )('does not retry %s after %i', (method, status) => {
    send(method);
    fail(status);
    expect(outcome.error?.status).toBe(status);
    expectNoMoreRequests();
  });

  it('sends no retry after the caller unsubscribes during the delay', () => {
    const subscription = send();
    fail(503);
    subscription.unsubscribe();
    expectNoMoreRequests();
  });
});
