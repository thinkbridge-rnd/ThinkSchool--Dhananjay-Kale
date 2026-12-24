import {
  HttpClient,
  HttpErrorResponse,
  HttpInterceptorFn,
  provideHttpClient,
  withInterceptors,
} from '@angular/common/http';
import {
  HttpTestingController,
  TestRequest,
  provideHttpClientTesting,
} from '@angular/common/http/testing';
import { Type } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { tap } from 'rxjs';

import { appConfig, httpInterceptors } from './app.config';
import { authInterceptor } from './auth/auth.interceptor';
import { AUTH_STORAGE_KEY, AuthService } from './auth/auth.service';
import { ApiError } from './core/http/models/api-error.model';
import { CreateQuoteForm } from './create-quote-form/create-quote-form';
import { Login } from './login/login';
import { QuotesDashboard } from './quotes-dashboard/quotes-dashboard';
import { SignalQuoteForm } from './signal-quote-form/signal-quote-form';

const UNAUTHORIZED = { status: 401, statusText: 'Unauthorized' };
const UNAVAILABLE = { status: 503, statusText: 'Service Unavailable' };
const unauthorizedBody = { title: 'Unauthorized', status: 401, traceId: 'trace-401' };
const renewed = { access_token: 'access-2', refresh_token: 'refresh-2', expires_in: 900 };
const LIST_URL = '/api/quotes?page=1&size=20';

/** Runs against the app's real providers, so it covers the registered interceptors and order. */
describe('appConfig HTTP pipeline', () => {
  let http: HttpTestingController;
  let fixture: ComponentFixture<unknown> | undefined;

  const bearer = (req: TestRequest) => req.request.headers.get('Authorization');

  function signIn(): void {
    sessionStorage.setItem(
      AUTH_STORAGE_KEY,
      JSON.stringify({ accessToken: 'access-1', refreshToken: 'refresh-1' }),
    );
  }

  function get(url: string): { value?: unknown; error?: unknown } {
    const outcome: { value?: unknown; error?: unknown } = {};
    TestBed.inject(HttpClient)
      .get(url)
      .subscribe({
        next: (value) => (outcome.value = value),
        error: (error: unknown) => (outcome.error = error),
      });
    return outcome;
  }

  beforeEach(() => {
    localStorage.clear();
    sessionStorage.clear();
    vi.useFakeTimers();
    TestBed.configureTestingModule({
      providers: [...appConfig.providers, provideHttpClientTesting()],
    });
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    vi.advanceTimersByTime(60_000); // any unexpected retry is now pending, so verify() reports it
    http.verify();
    fixture?.nativeElement.remove();
    fixture = undefined;
    vi.useRealTimers();
  });

  describe('authentication', () => {
    it('gives authInterceptor the original 401, before it is mapped', () => {
      signIn();
      const received: unknown[] = [];
      const probe: HttpInterceptorFn = (req, next) =>
        next(req).pipe(tap({ error: (error: unknown) => received.push(error) }));
      const withProbe = httpInterceptors.flatMap((i) => (i === authInterceptor ? [i, probe] : [i]));
      TestBed.resetTestingModule();
      TestBed.configureTestingModule({
        providers: [provideHttpClient(withInterceptors(withProbe)), provideHttpClientTesting()],
      });
      http = TestBed.inject(HttpTestingController);

      get('/api/quotes/1');
      http.expectOne('/api/quotes/1').flush(unauthorizedBody, UNAUTHORIZED);
      http.expectOne('/api/auth/refresh').flush(renewed);
      http.expectOne('/api/quotes/1').flush({ id: 1 });

      expect(received).toHaveLength(1);
      expect(received[0]).toBeInstanceOf(HttpErrorResponse);
      expect(received[0]).not.toBeInstanceOf(ApiError);
    });

    it('refreshes after a 401 and repeats the request, hiding the error from the caller', () => {
      signIn();
      const outcome = get('/api/quotes/1');
      const first = http.expectOne('/api/quotes/1');
      expect(bearer(first)).toBe('Bearer access-1');
      first.flush(unauthorizedBody, UNAUTHORIZED);
      http.expectOne('/api/auth/refresh').flush(renewed);

      const repeated = http.expectOne('/api/quotes/1');
      expect(bearer(repeated)).toBe('Bearer access-2');
      repeated.flush({ id: 1 });
      expect(outcome).toEqual({ value: { id: 1 } });
    });

    it('also retries a transient failure of the repeated request, with the new token', () => {
      signIn();
      const outcome = get('/api/quotes/1');
      http.expectOne('/api/quotes/1').flush(null, UNAUTHORIZED);
      http.expectOne('/api/auth/refresh').flush(renewed);
      http.expectOne('/api/quotes/1').flush(null, UNAVAILABLE);
      vi.advanceTimersByTime(300);

      const retried = http.expectOne('/api/quotes/1');
      expect(bearer(retried)).toBe('Bearer access-2');
      retried.flush({ id: 1 });
      expect(outcome).toEqual({ value: { id: 1 } });
    });

    it('uses one refresh for concurrent 401s', () => {
      signIn();
      const urls = ['/api/quotes/1', '/api/quotes/2'];
      const outcomes = urls.map(get);
      for (const url of urls) {
        http.expectOne(url).flush(null, UNAUTHORIZED);
      }
      http.expectOne('/api/auth/refresh').flush(renewed);
      for (const url of urls) {
        http.expectOne(url).flush('ok');
      }
      expect(outcomes).toEqual([{ value: 'ok' }, { value: 'ok' }]);
    });

    it('signs out and maps the original 401 when the refresh fails, without retrying it', () => {
      signIn();
      const outcome = get('/api/quotes/1');
      http.expectOne('/api/quotes/1').flush(unauthorizedBody, UNAUTHORIZED);
      http.expectOne('/api/auth/refresh').flush(null, UNAVAILABLE);

      expect(outcome.error).toBeInstanceOf(ApiError);
      expect(outcome.error).toMatchObject({ status: 401, traceId: 'trace-401' });
      expect(TestBed.inject(AuthService).isAuthenticated()).toBe(false);
    });

    it('sends login and logout once and without a token when they fail', () => {
      signIn();
      const auth = TestBed.inject(AuthService);
      let error: unknown;
      auth.login('user@example.com', 'pw').subscribe({ error: (e: unknown) => (error = e) });
      const login = http.expectOne('/api/auth/login');
      expect(bearer(login)).toBeNull();
      login.flush(null, UNAVAILABLE);
      expect(error).toBeInstanceOf(ApiError);

      auth.logout();
      const logout = http.expectOne('/api/auth/logout');
      expect(bearer(logout)).toBeNull();
      logout.flush(null, UNAVAILABLE);
      expect(auth.isAuthenticated()).toBe(false);
    });
  });

  describe('components', () => {
    let el: HTMLElement;

    /** Runs pending microtasks and the change-detection timers, but no 300 ms retry. */
    const settle = () => vi.advanceTimersByTimeAsync(50);
    const content = (selector: string) => el.querySelector(selector)?.textContent?.trim() ?? '';

    async function create(component: Type<unknown>): Promise<void> {
      fixture = TestBed.createComponent(component);
      el = fixture.nativeElement;
      document.body.appendChild(el);
      await settle();
    }

    async function fillAndSubmit(values: Record<string, string>): Promise<void> {
      for (const [selector, value] of Object.entries(values)) {
        const field = el.querySelector<HTMLInputElement>(selector)!;
        field.value = value;
        field.dispatchEvent(new Event('input', { bubbles: true }));
        field.dispatchEvent(new Event('blur'));
      }
      await settle();
      el.querySelector<HTMLButtonElement>('button[type="submit"]')!.click();
      await settle();
    }

    it('dashboard: keeps loading while retrying, then shows the quotes', async () => {
      await create(QuotesDashboard);
      http.expectOne(LIST_URL).flush(null, UNAVAILABLE);
      await settle();
      expect(el.querySelector('[data-testid="state-loading"]')).not.toBeNull();
      expect(el.querySelector('[data-testid="state-error"]')).toBeNull();

      await vi.advanceTimersByTimeAsync(300);
      const items = [{ id: 1, author: 'Seneca', text: 'Luck.' }];
      http.expectOne(LIST_URL).flush({ items, page: 1, size: 20, totalCount: 1 });
      await settle();
      expect(el.querySelectorAll('.quote-card')).toHaveLength(1);
    });

    it('dashboard: shows the friendly network message once the retries are used up', async () => {
      await create(QuotesDashboard);
      for (const delay of [300, 600, 0]) {
        http.expectOne(LIST_URL).error(new ProgressEvent('error'));
        await vi.advanceTimersByTimeAsync(delay);
      }
      await settle();
      expect(content('[data-testid="state-error"] p')).toContain('Could not reach the Quotes API');
    });

    it.each([
      ['create-quote form', CreateQuoteForm, 'create-quote'],
      ['signal-quote form', SignalQuoteForm, 'signal-quote'],
    ] as const)('%s: shows server validation errors on their fields', async (_, form, prefix) => {
      signIn();
      await create(form);
      await fillAndSubmit({ [`#${prefix}-author`]: 'Ada', [`#${prefix}-text`]: 'A quote.' });
      http
        .expectOne('/api/quotes')
        .flush({ errors: { Author: ['Bad author.'] } }, { status: 400, statusText: 'Bad Request' });
      await settle();

      expect(content(`#${prefix}-author-error`)).toBe('Bad author.');
      expect(el.querySelector('.message-error')!.textContent).toBe('');
    });

    it('login: keeps its own message for rejected credentials', async () => {
      await create(Login);
      await fillAndSubmit({ '#login-email': 'user@example.com', '#login-password': 'wrong' });
      http.expectOne('/api/auth/login').flush(unauthorizedBody, UNAUTHORIZED);
      await settle();
      expect(content('[data-testid="login-error"]')).toBe('The email or password is incorrect.');
    });
  });
});
