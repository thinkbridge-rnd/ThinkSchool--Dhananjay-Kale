import { Location } from '@angular/common';
import {
  HttpTestingController,
  TestRequest,
  provideHttpClientTesting,
} from '@angular/common/http/testing';
import { provideLocationMocks } from '@angular/common/testing';
import { TestBed } from '@angular/core/testing';
import { Router } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';

import { appConfig } from '../app.config';
import { Quote } from '../quotes/quote.model';

const quote = (id: number): Quote => ({ id, author: `Author ${id}`, text: `Text ${id}` });

/** Runs signed out against the app's real routes and providers. */
describe('quotes browser', () => {
  let harness: RouterTestingHarness;
  let http: HttpTestingController;
  let router: Router;

  const el = () => harness.routeNativeElement!;
  const testId = (id: string) => el().querySelector<HTMLElement>(`[data-testid="${id}"]`);
  const link = (text: string) =>
    Array.from(el().querySelectorAll('a')).find((a) => a.textContent?.trim().startsWith(text));

  /** Waits for the request, because the lazy routes load first. */
  const request = (url: string): Promise<TestRequest> => vi.waitFor(() => http.expectOne(url));

  async function settle(): Promise<void> {
    await vi.waitFor(() => expect(router.currentNavigation()).toBeNull());
    await harness.fixture.whenStable();
  }

  async function answerList(page: number, items: Quote[], totalCount = 45): Promise<void> {
    (await request(`/api/quotes?page=${page}&size=20`)).flush({
      items,
      page,
      size: 20,
      totalCount,
    });
    await settle();
  }

  async function answerDetail(id: number): Promise<void> {
    (await request(`/api/quotes/${id}`)).flush(quote(id));
    await settle();
  }

  async function open(url: string, answer: () => Promise<void>): Promise<void> {
    const navigation = harness.navigateByUrl(url);
    await answer();
    await navigation;
  }

  beforeEach(async () => {
    localStorage.clear();
    sessionStorage.clear();
    TestBed.configureTestingModule({
      providers: [...appConfig.providers, provideHttpClientTesting(), provideLocationMocks()],
    });
    http = TestBed.inject(HttpTestingController);
    router = TestBed.inject(Router);
    router.setUpLocationChangeListener(); // makes Location.back() navigate, as in the app
    harness = await RouterTestingHarness.create();
  });

  afterEach(() => http.verify());

  it('lists page 1 without a session or a page parameter', async () => {
    await open('/quotes', () => answerList(1, [quote(1), quote(2)]));
    expect(router.url).toBe('/quotes');
    expect(el().querySelectorAll('.card')).toHaveLength(2);
    expect(el().textContent).toContain('Page 1 of 3');
    expect(link('Previous')).toBeUndefined();
  });

  it('returns to the same page with browser Back and with the link', async () => {
    await open('/quotes', () => answerList(1, [quote(1)]));
    link('Next')!.click();
    await answerList(2, [quote(21)]);
    expect(router.url).toBe('/quotes?page=2');

    link('View details')!.click();
    await answerDetail(21);
    expect(router.url).toBe('/quotes/21?page=2');
    expect(testId('quote')!.textContent).toContain('Text 21');
    expect(link('Back to quotes')!.getAttribute('href')).toBe('/quotes?page=2');

    TestBed.inject(Location).back();
    await answerList(2, [quote(21)]);
    expect(router.url).toBe('/quotes?page=2');
    expect(el().textContent).toContain('Page 2 of 3');
  });

  it('treats an invalid page as page 1', async () => {
    await open('/quotes?page=abc', () => answerList(1, [quote(1)]));
    expect(el().textContent).toContain('Page 1 of 3');
  });

  it('offers a way back from a page past the end', async () => {
    await open('/quotes?page=99', () => answerList(99, []));
    expect(testId('list-empty')).not.toBeNull();
    expect(link('Go to page 1')!.getAttribute('href')).toBe('/quotes');
    expect(el().querySelector('.pager')).toBeNull();
  });

  it('shows a list error and loads again on retry', async () => {
    await open('/quotes?page=2', async () =>
      (await request('/api/quotes?page=2&size=20')).flush(null, {
        status: 500,
        statusText: 'Internal Server Error',
      }),
    );
    expect(testId('list-error')!.textContent).toContain('500');

    testId('list-error')!.querySelector('button')!.click();
    await answerList(2, [quote(21)]);
    expect(testId('list-error')).toBeNull();
    expect(el().querySelectorAll('.card')).toHaveLength(1);
  });

  it.each(['abc', '0', '-1', '1.5'])('rejects the id "%s" without a request', async (id) => {
    await harness.navigateByUrl(`/quotes/${id}`);
    http.expectNone(() => true);
    expect(testId('detail-error')!.textContent).toContain(`“${id}” is not a valid quote id.`);
    expect(testId('detail-error')!.querySelector('button')).toBeNull();
  });

  it('explains that a quote does not exist', async () => {
    await open('/quotes/999999', async () =>
      (await request('/api/quotes/999999')).flush(null, { status: 404, statusText: 'Not Found' }),
    );
    expect(testId('detail-error')!.textContent).toContain('Quote #999999 was not found.');
    expect(testId('detail-error')!.querySelector('button')).toBeNull();
  });

  it('shows a detail error and loads again on retry', async () => {
    await open('/quotes/7', async () =>
      (await request('/api/quotes/7')).flush(null, { status: 500, statusText: 'Error' }),
    );
    testId('detail-error')!.querySelector('button')!.click();
    await answerDetail(7);
    expect(testId('quote')!.textContent).toContain('Text 7');
  });

  it('loads the new quote when only the id changes', async () => {
    await open('/quotes/1', () => answerDetail(1));
    await open('/quotes/2', () => answerDetail(2));
    expect(testId('quote')!.textContent).toContain('Text 2');
  });

  it('runs a View Transition between elements with the same name', async () => {
    const startViewTransition = vi.fn((update: () => Promise<void>) => {
      const done = Promise.resolve().then(update);
      return { updateCallbackDone: done, ready: done, finished: done, skipTransition: vi.fn() };
    });
    Object.assign(document, { startViewTransition });
    vi.stubGlobal('matchMedia', () => ({ matches: false }));
    try {
      await open('/quotes', () => answerList(1, [quote(1)]));
      // Not asserted for the first navigation: appConfig, and so its skip flag, is shared by tests.
      startViewTransition.mockClear();
      const name = (e: HTMLElement) => e.style.getPropertyValue('view-transition-name');
      expect(name(el().querySelector<HTMLElement>('.card')!)).toBe('quote-1');

      link('View details')!.click();
      await answerDetail(1);
      expect(startViewTransition).toHaveBeenCalledTimes(1);
      expect(name(testId('quote')!)).toBe('quote-1');
    } finally {
      delete (document as Partial<Document>).startViewTransition;
      vi.unstubAllGlobals();
    }
  });
});
