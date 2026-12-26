import {
  HttpClient,
  HttpErrorResponse,
  provideHttpClient,
  withInterceptors,
} from '@angular/common/http';
import {
  HttpTestingController,
  TestRequest,
  provideHttpClientTesting,
} from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';

import { API_BASE_URL, PRODUCTION_API_BASE_URL } from '../core/config/api.config';
import { authInterceptor } from './auth.interceptor';
import { AUTH_STORAGE_KEY, AuthService } from './auth.service';

const UNAUTHORIZED = { status: 401, statusText: 'Unauthorized' };
const renewed = { access_token: 'access-2', refresh_token: 'refresh-2', expires_in: 900 };

describe('authInterceptor', () => {
  let client: HttpClient;
  let http: HttpTestingController;

  function setUp(signedIn = true, apiBaseUrl = ''): void {
    if (signedIn) {
      sessionStorage.setItem(
        AUTH_STORAGE_KEY,
        JSON.stringify({ accessToken: 'access-1', refreshToken: 'refresh-1' }),
      );
    }
    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(withInterceptors([authInterceptor])),
        provideHttpClientTesting(),
        { provide: API_BASE_URL, useValue: apiBaseUrl },
      ],
    });
    client = TestBed.inject(HttpClient);
    http = TestBed.inject(HttpTestingController);
  }

  const bearer = (req: TestRequest) => req.request.headers.get('Authorization');

  /** Subscribes and records the outcome. */
  function send(url: string, body: unknown = {}): { value?: unknown; error?: HttpErrorResponse } {
    const outcome: { value?: unknown; error?: HttpErrorResponse } = {};
    client.post(url, body).subscribe({
      next: (value) => (outcome.value = value),
      error: (error: HttpErrorResponse) => (outcome.error = error),
    });
    return outcome;
  }

  beforeEach(() => sessionStorage.clear());
  afterEach(() => http.verify());

  it.each(['/api/quotes', `${location.origin}/api/quotes`])('adds the token to %s', (url) => {
    setUp();
    send(url);
    const req = http.expectOne(url);
    expect(bearer(req)).toBe('Bearer access-1');
    req.flush({});
  });

  it.each([
    'https://example.com/api/quotes',
    '//example.com/api/quotes',
    '/assets/data.json',
    '/apiary/quotes',
  ])('does not add the token to %s, or refresh after its 401', (url) => {
    setUp();
    const outcome = send(url);
    const req = http.expectOne(url);
    expect(bearer(req)).toBeNull();
    req.flush(null, UNAUTHORIZED);
    expect(outcome.error?.status).toBe(401);
  });

  it('passes requests and 401s through when signed out', () => {
    setUp(false);
    const outcome = send('/api/quotes');
    const req = http.expectOne('/api/quotes');
    expect(bearer(req)).toBeNull();
    req.flush(null, UNAUTHORIZED);
    expect(outcome.error?.status).toBe(401);
  });

  it('refreshes after a 401 and retries the original request', () => {
    setUp();
    const outcome = send('/api/quotes', { author: 'Ada', text: 'A quote.' });
    http.expectOne('/api/quotes').flush(null, UNAUTHORIZED);
    http.expectOne('/api/auth/refresh').flush(renewed);

    const retry = http.expectOne({ method: 'POST', url: '/api/quotes' });
    expect(bearer(retry)).toBe('Bearer access-2');
    expect(retry.request.body).toEqual({ author: 'Ada', text: 'A quote.' });
    retry.flush({ id: 1 });
    expect(outcome.value).toEqual({ id: 1 });
  });

  it('retries only once when the retry is also rejected', () => {
    setUp();
    const outcome = send('/api/quotes');
    http.expectOne('/api/quotes').flush(null, UNAUTHORIZED);
    http.expectOne('/api/auth/refresh').flush(renewed);
    http.expectOne('/api/quotes').flush(null, UNAUTHORIZED);

    expect(outcome.error?.status).toBe(401);
    // afterEach → http.verify() proves there was no further refresh or retry.
  });

  it('does not refresh after errors other than 401', () => {
    setUp();
    const outcome = send('/api/quotes');
    http.expectOne('/api/quotes').flush(null, { status: 403, statusText: 'Forbidden' });
    expect(outcome.error?.status).toBe(403);
  });

  it('signs out and returns the original 401 when the refresh fails', () => {
    setUp();
    const outcome = send('/api/quotes');
    http.expectOne('/api/quotes').flush(null, UNAUTHORIZED);
    http.expectOne('/api/auth/refresh').flush(null, { status: 500, statusText: 'Server Error' });

    expect(outcome.error?.status).toBe(401);
    expect(outcome.error?.url).toContain('/api/quotes');
    expect(TestBed.inject(AuthService).isAuthenticated()).toBe(false);
  });

  it.each(['/api/auth/login', '/api/auth/refresh', '/api/auth/logout'])(
    'does not add a token to %s or refresh after its 401',
    (url) => {
      setUp();
      const outcome = send(url);
      const req = http.expectOne(url);
      expect(bearer(req)).toBeNull();
      req.flush(null, UNAUTHORIZED);
      expect(outcome.error?.status).toBe(401);
    },
  );

  describe('with the Azure API as the configured base URL', () => {
    const API = PRODUCTION_API_BASE_URL;

    it('adds the token to the API, and refreshes and retries there after a 401', () => {
      setUp(true, API);
      const outcome = send(`${API}/api/quotes`);
      const first = http.expectOne(`${API}/api/quotes`);
      expect(bearer(first)).toBe('Bearer access-1');
      first.flush(null, UNAUTHORIZED);

      const refresh = http.expectOne(`${API}/api/auth/refresh`);
      expect(bearer(refresh)).toBeNull();
      refresh.flush(renewed);

      const retry = http.expectOne(`${API}/api/quotes`);
      expect(bearer(retry)).toBe('Bearer access-2');
      retry.flush({ id: 1 });
      expect(outcome.value).toEqual({ id: 1 });
    });

    it.each([
      `${API}/api/auth/login`,
      `${API}/api/auth/refresh`,
      `${API}/api/auth/logout`,
      `${API}/health`,
      '/api/quotes', // the static site's own origin is not the API
      'https://example.com/api/quotes',
      `${API}.example.com/api/quotes`,
      `${API.replace('https:', 'http:')}/api/quotes`,
    ])('does not add the token to %s, or refresh after its 401', (url) => {
      setUp(true, API);
      const outcome = send(url);
      const req = http.expectOne(url);
      expect(bearer(req)).toBeNull();
      req.flush(null, UNAUTHORIZED);
      expect(outcome.error?.status).toBe(401);
    });
  });

  it('uses one refresh for simultaneous 401s', () => {
    setUp();
    const urls = ['/api/quotes/1', '/api/quotes/2', '/api/quotes/3'];
    const outcomes = urls.map((url) => send(url));
    const requests = urls.map((url) => http.expectOne(url));

    requests[0].flush(null, UNAUTHORIZED);
    requests[1].flush(null, UNAUTHORIZED);
    http.expectOne('/api/auth/refresh').flush(renewed);
    requests[2].flush(null, UNAUTHORIZED); // arrives after the refresh finished

    for (const url of urls) {
      const retry = http.expectOne(url);
      expect(bearer(retry)).toBe('Bearer access-2');
      retry.flush('ok');
    }
    expect(outcomes.map((o) => o.value)).toEqual(['ok', 'ok', 'ok']);
  });
});
