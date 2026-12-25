import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { Router, provideRouter } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';

import { routes } from '../app.routes';
import { AUTH_STORAGE_KEY } from '../auth/auth.service';
import { Login } from '../login/login';
import { SignalQuoteForm } from '../signal-quote-form/signal-quote-form';

describe('authGuard on /signal-quote-form', () => {
  beforeEach(() => {
    sessionStorage.clear();
    TestBed.configureTestingModule({
      providers: [provideRouter(routes), provideHttpClient(), provideHttpClientTesting()],
    });
  });

  afterEach(() => sessionStorage.clear());

  it('opens the form for a stored session', async () => {
    sessionStorage.setItem(
      AUTH_STORAGE_KEY,
      JSON.stringify({ accessToken: 'access-1', refreshToken: 'refresh-1' }),
    );
    const harness = await RouterTestingHarness.create();
    await harness.navigateByUrl('/signal-quote-form', SignalQuoteForm);
    expect(TestBed.inject(Router).url).toBe('/signal-quote-form');
  });

  it('redirects to login when signed out, then returns to the form after logging in', async () => {
    const harness = await RouterTestingHarness.create();
    await harness.navigateByUrl('/signal-quote-form?from=test', Login);
    const router = TestBed.inject(Router);
    expect(router.parseUrl(router.url).queryParams).toEqual({
      returnUrl: '/signal-quote-form?from=test',
    });

    const el = harness.routeNativeElement!;
    for (const [selector, value] of [
      ['#login-email', 'user@example.com'],
      ['#login-password', 'test-password'],
    ]) {
      const field = el.querySelector<HTMLInputElement>(selector)!;
      field.value = value;
      field.dispatchEvent(new Event('input'));
    }
    el.querySelector<HTMLButtonElement>('button[type="submit"]')!.click();
    TestBed.inject(HttpTestingController)
      .expectOne('/api/auth/login')
      .flush({ access_token: 'access-1', refresh_token: 'refresh-1', expires_in: 900 });

    await vi.waitFor(() => expect(router.url).toBe('/signal-quote-form?from=test'));
  });
});
