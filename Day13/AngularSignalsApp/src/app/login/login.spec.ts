import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { ActivatedRoute, Router, convertToParamMap, provideRouter } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';

import { routes } from '../app.routes';
import { AuthService } from '../auth/auth.service';
import { Login } from './login';

describe('Login', () => {
  let fixture: ComponentFixture<Login>;
  let el: HTMLElement;
  let http: HttpTestingController;

  const email = () => el.querySelector<HTMLInputElement>('#login-email')!;
  const password = () => el.querySelector<HTMLInputElement>('#login-password')!;
  const button = () => el.querySelector<HTMLButtonElement>('button[type="submit"]')!;
  const content = (selector: string) => el.querySelector(selector)?.textContent?.trim() ?? '';
  const submitError = () => content('[data-testid="login-error"]');

  async function submit(emailValue: string, passwordValue: string): Promise<void> {
    for (const [field, value] of [
      [email(), emailValue],
      [password(), passwordValue],
    ] as const) {
      field.value = value;
      field.dispatchEvent(new Event('input'));
    }
    button().click();
    await fixture.whenStable();
  }
  const submitValid = () => submit('user@example.com', 'test-password');

  beforeEach(async () => {
    sessionStorage.clear();
    TestBed.configureTestingModule({
      imports: [Login],
      providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter([])],
    });
    http = TestBed.inject(HttpTestingController);
    fixture = TestBed.createComponent(Login);
    el = fixture.nativeElement;
    document.body.appendChild(el); // focus() only works on attached elements
    await fixture.whenStable();
  });

  afterEach(() => {
    http.verify();
    el.remove();
  });

  it('labels both fields and shows no errors initially', () => {
    expect(email().labels?.[0].textContent).toBe('Email');
    expect(password().labels?.[0].textContent).toBe('Password');
    expect(password().type).toBe('password');
    expect(el.querySelector('.field-error')).toBeNull();
  });

  it('requires both fields and focuses the first invalid one', async () => {
    await submit('', '');

    expect(content('#login-email-error')).toBe('Email is required.');
    expect(content('#login-password-error')).toBe('Password is required.');
    expect(email().getAttribute('aria-invalid')).toBe('true');
    expect(email().getAttribute('aria-describedby')).toBe('login-email-error');
    expect(document.activeElement).toBe(email());
  });

  it('rejects an invalid email without calling the API', async () => {
    await submit('not-an-email', 'test-password');
    expect(content('#login-email-error')).toBe('Enter a valid email address.');
    expect(content('#login-password-error')).toBe('');
  });

  it('shows the loading state and ignores repeated submissions', async () => {
    await submitValid();
    expect(button().textContent).toContain('Logging in…');
    expect(button().getAttribute('aria-disabled')).toBe('true');

    button().click();
    await fixture.whenStable();
    http.expectOne('/api/auth/login').flush(null, { status: 401, statusText: 'Unauthorized' });
    await fixture.whenStable();

    expect(button().textContent).toContain('Log in');
    expect(button().getAttribute('aria-disabled')).toBe('false');
  });

  it('navigates to the dashboard after a successful login', async () => {
    const navigate = vi.spyOn(TestBed.inject(Router), 'navigateByUrl').mockResolvedValue(true);
    await submitValid();

    const req = http.expectOne('/api/auth/login');
    expect(req.request.body).toEqual({ email: 'user@example.com', password: 'test-password' });
    expect(navigate).not.toHaveBeenCalled();
    req.flush({ access_token: 'access-1', refresh_token: 'refresh-1', expires_in: 900 });
    await fixture.whenStable();

    expect(navigate).toHaveBeenCalledExactlyOnceWith('/');
    expect(TestBed.inject(AuthService).isAuthenticated()).toBe(true);
    expect(el.textContent).not.toContain('access-1');
  });

  it.each([
    ['/signal-quote-form', '/signal-quote-form'],
    ['/quotes/21?page=2', '/quotes/21?page=2'],
    ['https://evil.example', '/'],
    ['//evil.example', '/'],
    ['/\\\\evil.example', '/'],
    ['javascript:alert(1)', '/'],
    ['signal-quote-form', '/'],
    ['/%', '/'],
    ['/login?returnUrl=%2Flogin', '/'],
    ['', '/'],
  ])('with returnUrl "%s", opens "%s" after logging in', async (returnUrl, expected) => {
    vi.spyOn(console, 'warn').mockImplementation(() => {}); // the router reports malformed URLs
    const navigate = vi.spyOn(TestBed.inject(Router), 'navigateByUrl').mockResolvedValue(true);
    vi.spyOn(TestBed.inject(ActivatedRoute).snapshot, 'queryParamMap', 'get').mockReturnValue(
      convertToParamMap({ returnUrl }),
    );
    await submitValid();
    http
      .expectOne('/api/auth/login')
      .flush({ access_token: 'access-1', refresh_token: 'refresh-1', expires_in: 900 });
    await fixture.whenStable();
    expect(navigate).toHaveBeenCalledExactlyOnceWith(expected);
  });

  it('makes the button usable again when the navigation does not complete', async () => {
    const navigate = vi.spyOn(TestBed.inject(Router), 'navigateByUrl').mockResolvedValue(false);
    await submitValid();
    http
      .expectOne('/api/auth/login')
      .flush({ access_token: 'access-1', refresh_token: 'refresh-1', expires_in: 900 });
    await vi.waitFor(() => expect(button().getAttribute('aria-disabled')).toBe('false'));

    expect(button().textContent?.trim()).toBe('Log in');
    // Not retried: false can mean that the user has already navigated somewhere else.
    expect(navigate).toHaveBeenCalledExactlyOnceWith('/');
  });

  it.each([
    [401, 'The email or password is incorrect.'],
    [500, 'The server could not process the login (HTTP 500). Try again later.'],
  ])('explains HTTP %i', async (status, message) => {
    await submitValid();
    http.expectOne('/api/auth/login').flush(null, { status, statusText: 'Error' });
    await fixture.whenStable();
    expect(submitError()).toBe(message);
  });

  it('explains a network failure and clears the message on retry', async () => {
    await submitValid();
    http.expectOne('/api/auth/login').error(new ProgressEvent('error'));
    await fixture.whenStable();
    expect(submitError()).toContain('Could not reach the server.');

    await submitValid();
    expect(submitError()).toBe('');
    http.expectOne('/api/auth/login').flush(null, { status: 401, statusText: 'Unauthorized' });
  });
});

describe('Login with a returnUrl that matches no route', () => {
  it.each(['/(x:y)', '/quotes(x:y)'])('opens the dashboard for "%s"', async (returnUrl) => {
    sessionStorage.clear();
    TestBed.configureTestingModule({
      providers: [provideRouter(routes), provideHttpClient(), provideHttpClientTesting()],
    });
    const http = TestBed.inject(HttpTestingController);
    const router = TestBed.inject(Router);
    const harness = await RouterTestingHarness.create();
    const login = await harness.navigateByUrl(
      `/login?returnUrl=${encodeURIComponent(returnUrl)}`,
      Login,
    );
    login.form.setValue({ email: 'user@example.com', password: 'test-password' });
    login.submit();
    http
      .expectOne('/api/auth/login')
      .flush({ access_token: 'access-1', refresh_token: 'refresh-1', expires_in: 900 });

    await vi.waitFor(() => expect(router.url).toBe('/'));
    await vi.waitFor(() => expect(login.submitting()).toBe(false));
    http.expectOne('/api/quotes?page=1&size=20'); // the dashboard is open and loading its list
    http.verify();
    sessionStorage.clear();
  });
});
