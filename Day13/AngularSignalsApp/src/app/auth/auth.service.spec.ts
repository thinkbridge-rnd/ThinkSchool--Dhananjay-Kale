import { HttpErrorResponse, provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';

import { API_BASE_URL, PRODUCTION_API_BASE_URL } from '../core/config/api.config';
import { AUTH_STORAGE_KEY, AuthService, TokenResponse } from './auth.service';

const tokens = (n: number): TokenResponse => ({
  access_token: `access-${n}`,
  refresh_token: `refresh-${n}`,
  expires_in: 900,
});
const session = (n: number) => ({ accessToken: `access-${n}`, refreshToken: `refresh-${n}` });
const stored = () => JSON.parse(sessionStorage.getItem(AUTH_STORAGE_KEY) ?? 'null');

describe('AuthService', () => {
  let http: HttpTestingController;

  /** Creates the service, optionally with raw data already in sessionStorage. */
  function create(raw?: string): AuthService {
    if (raw !== undefined) {
      sessionStorage.setItem(AUTH_STORAGE_KEY, raw);
    }
    return TestBed.inject(AuthService);
  }
  const createSignedIn = () => create(JSON.stringify(session(1)));

  beforeEach(() => {
    localStorage.clear();
    sessionStorage.clear();
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting()],
    });
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => http.verify());

  it('logs in and stores the tokens in sessionStorage only', () => {
    const service = create();
    expect(service.isAuthenticated()).toBe(false);

    service.login('user@example.com', 'test-password').subscribe();
    const req = http.expectOne({ method: 'POST', url: '/api/auth/login' });
    expect(req.request.body).toEqual({ email: 'user@example.com', password: 'test-password' });
    req.flush(tokens(1));

    expect(service.isAuthenticated()).toBe(true);
    expect(service.getAccessToken()).toBe('access-1');
    expect(stored()).toEqual(session(1));
    expect(localStorage.length).toBe(0);
  });

  it('sends login, refresh and logout to the Azure API when that is the configured base URL', () => {
    TestBed.resetTestingModule();
    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        { provide: API_BASE_URL, useValue: PRODUCTION_API_BASE_URL },
      ],
    });
    http = TestBed.inject(HttpTestingController);
    const service = create();
    const url = `${PRODUCTION_API_BASE_URL}/api/auth`;

    service.login('user@example.com', 'test-password').subscribe();
    http.expectOne({ method: 'POST', url: `${url}/login` }).flush(tokens(1));
    service.refreshAccessToken().subscribe();
    http.expectOne({ method: 'POST', url: `${url}/refresh` }).flush(tokens(2));
    service.logout();
    http.expectOne({ method: 'POST', url: `${url}/logout` }).flush(null);
  });

  it('stays signed out and surfaces the 401 for invalid credentials', () => {
    const service = create();
    let error: unknown;

    service.login('user@example.com', 'wrong').subscribe({ error: (e: unknown) => (error = e) });
    http.expectOne('/api/auth/login').flush(null, { status: 401, statusText: 'Unauthorized' });

    expect((error as HttpErrorResponse).status).toBe(401);
    expect(service.isAuthenticated()).toBe(false);
    expect(stored()).toBeNull();
  });

  it('rejects a login response without tokens', () => {
    const service = create();
    let failed = false;

    service.login('user@example.com', 'test-password').subscribe({ error: () => (failed = true) });
    http.expectOne('/api/auth/login').flush({ expires_in: 900 });

    expect(failed).toBe(true);
    expect(service.isAuthenticated()).toBe(false);
  });

  it('restores a stored session', () => {
    const service = createSignedIn();
    expect(service.isAuthenticated()).toBe(true);
    expect(service.getAccessToken()).toBe('access-1');
  });

  it.each([
    'not json',
    'null',
    '42',
    '{}',
    '{"accessToken":"a"}',
    '{"accessToken":1,"refreshToken":2}',
  ])('starts signed out when the stored data is %s', (raw) => {
    const service = create(raw);
    expect(service.isAuthenticated()).toBe(false);
    expect(service.getAccessToken()).toBeNull();
  });

  it('stores the rotated refresh token and uses it for the next refresh', () => {
    const service = createSignedIn();
    let token = '';

    service.refreshAccessToken().subscribe((t) => (token = t));
    const first = http.expectOne({ method: 'POST', url: '/api/auth/refresh' });
    expect(first.request.body).toEqual({ refreshToken: 'refresh-1' });
    first.flush(tokens(2));
    expect(token).toBe('access-2');
    expect(stored()).toEqual(session(2));

    service.refreshAccessToken().subscribe();
    const second = http.expectOne('/api/auth/refresh');
    expect(second.request.body).toEqual({ refreshToken: 'refresh-2' });
    second.flush(tokens(3));
    expect(service.getAccessToken()).toBe('access-3');
  });

  it('shares one refresh between callers and finishes it even if they unsubscribe', () => {
    const service = createSignedIn();
    const first = service.refreshAccessToken().subscribe();
    const second = service.refreshAccessToken().subscribe();
    const req = http.expectOne('/api/auth/refresh');

    first.unsubscribe();
    second.unsubscribe();
    expect(req.cancelled).toBe(false);
    req.flush(tokens(2));
    expect(stored()).toEqual(session(2));
  });

  it('clears the session when the refresh fails', () => {
    const service = createSignedIn();
    let failed = false;

    service.refreshAccessToken().subscribe({ error: () => (failed = true) });
    http.expectOne('/api/auth/refresh').flush(null, { status: 401, statusText: 'Unauthorized' });

    expect(failed).toBe(true);
    expect(service.isAuthenticated()).toBe(false);
    expect(stored()).toBeNull();
  });

  it('fails without a request when there is no session to refresh', () => {
    let failed = false;
    create()
      .refreshAccessToken()
      .subscribe({ error: () => (failed = true) });
    expect(failed).toBe(true);
  });

  it('logout clears the tokens at once and revokes the refresh token', () => {
    const service = createSignedIn();

    service.logout();
    expect(service.isAuthenticated()).toBe(false);
    expect(stored()).toBeNull();

    const req = http.expectOne({ method: 'POST', url: '/api/auth/logout' });
    expect(req.request.body).toEqual({ refreshToken: 'refresh-1' });
    req.flush(null, { status: 500, statusText: 'Internal Server Error' }); // still signed out
    expect(service.isAuthenticated()).toBe(false);
  });

  it('logout during a refresh stays signed out and revokes the rotated token', () => {
    const service = createSignedIn();
    let failed = false;
    service.refreshAccessToken().subscribe({ error: () => (failed = true) });

    service.logout();
    http.expectOne('/api/auth/refresh').flush(tokens(2));

    expect(failed).toBe(true);
    expect(service.isAuthenticated()).toBe(false);
    expect(stored()).toBeNull();
    const req = http.expectOne('/api/auth/logout');
    expect(req.request.body).toEqual({ refreshToken: 'refresh-2' });
    req.flush(null);
  });
});
