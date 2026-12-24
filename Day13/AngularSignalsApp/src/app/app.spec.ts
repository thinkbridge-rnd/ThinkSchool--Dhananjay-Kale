import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';

import { App } from './app';
import { routes } from './app.routes';
import { Login } from './login/login';
import { QuotesDashboard } from './quotes-dashboard/quotes-dashboard';

describe('App', () => {
  beforeEach(() => {
    localStorage.clear();
    sessionStorage.clear();
    TestBed.configureTestingModule({
      imports: [App],
      providers: [provideRouter(routes), provideHttpClient(), provideHttpClientTesting()],
    });
  });

  afterEach(() => TestBed.inject(HttpTestingController).verify());

  it('should create the app', () => {
    const fixture = TestBed.createComponent(App);
    expect(fixture.componentInstance).toBeTruthy();
  });

  it('routes the empty path to the quotes dashboard', async () => {
    const harness = await RouterTestingHarness.create();
    const dashboard = await harness.navigateByUrl('/', QuotesDashboard);
    expect(dashboard).toBeInstanceOf(QuotesDashboard);
    TestBed.inject(HttpTestingController)
      .expectOne((req) => req.url === '/api/quotes')
      .flush({ items: [], page: 1, size: 20, totalCount: 0 });
  });

  it('routes /login to the login page', async () => {
    const harness = await RouterTestingHarness.create();
    expect(await harness.navigateByUrl('/login', Login)).toBeInstanceOf(Login);
  });
});
