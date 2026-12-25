import { provideHttpClient, withInterceptors } from '@angular/common/http';
import { HttpTestingController, TestRequest, provideHttpClientTesting } from '@angular/common/http/testing';
import { isStandalone } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { Observable, Subject, of } from 'rxjs';

import { authInterceptor } from '../auth/auth.interceptor';
import { AUTH_STORAGE_KEY } from '../auth/auth.service';
import { errorInterceptor } from '../core/http/interceptors/error.interceptor';
import { Quote, QuotePage } from '../quotes/quote.model';
import { QuotesApiService } from '../quotes/quotes-api.service';
import { PAGE_SIZE, SEARCH_TERM_STORAGE_KEY } from '../quotes-state-management/quotes-state.service';
import { QuotesDashboard } from './quotes-dashboard';

const sample: Quote[] = [
  { id: 1, author: 'Ada Lovelace', text: 'Imagination is the discovering faculty.' },
  { id: 2, author: 'Grace Hopper', text: 'A ship in port is safe, but that is not what ships are for.' },
  { id: 3, author: 'Alan Turing', text: 'We can only see a short distance ahead.' },
];

function page(items: Quote[], totalCount = items.length, pageNumber = 1): QuotePage {
  return { items, page: pageNumber, size: PAGE_SIZE, totalCount };
}

describe('QuotesDashboard', () => {
  let fixture: ComponentFixture<QuotesDashboard>;
  let component: QuotesDashboard;
  let http: HttpTestingController;
  let el: HTMLElement;

  const expectQuotesRequest = (pageNumber = 1): TestRequest =>
    http.expectOne(`/api/quotes?page=${pageNumber}&size=${PAGE_SIZE}`);

  /** Creates the component, answers its initial GET, and renders. */
  async function createWith(response: QuotePage): Promise<void> {
    fixture = TestBed.createComponent(QuotesDashboard);
    component = fixture.componentInstance;
    el = fixture.nativeElement;
    fixture.detectChanges(); // ngOnInit → load()
    expectQuotesRequest().flush(response);
    await fixture.whenStable();
  }

  const ids = () => component.filteredQuotes().map((q) => q.id);
  const renderedAuthors = () =>
    Array.from(el.querySelectorAll('.quote-card .author')).map((n) => n.textContent?.trim());
  const renderedIds = () =>
    Array.from(el.querySelectorAll<HTMLElement>('[data-testid^="select-quote-"]')).map((n) =>
      Number(n.dataset['testid']!.replace('select-quote-', '')),
    );
  const testId = (id: string) => el.querySelector(`[data-testid="${id}"]`);
  const search = (term: string) => {
    const input = el.querySelector<HTMLInputElement>('input[type="search"]')!;
    input.value = term;
    input.dispatchEvent(new Event('input'));
  };

  beforeEach(() => {
    localStorage.clear();
    sessionStorage.clear();
    TestBed.configureTestingModule({
      imports: [QuotesDashboard],
      providers: [
        provideHttpClient(withInterceptors([errorInterceptor, authInterceptor])),
        provideHttpClientTesting(),
        provideRouter([]),
      ],
    });
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => http.verify());

  it('is a standalone component and can be created', async () => {
    expect(isStandalone(QuotesDashboard)).toBe(true);
    await createWith(page(sample));
    expect(component).toBeTruthy();
  });

  it('shows the loading state until the API responds', async () => {
    fixture = TestBed.createComponent(QuotesDashboard);
    component = fixture.componentInstance;
    el = fixture.nativeElement;
    fixture.detectChanges();

    expect(component.viewState()).toBe('loading');
    expect(testId('state-loading')).not.toBeNull();

    expectQuotesRequest().flush(page(sample));
    await fixture.whenStable();
    expect(testId('state-loading')).toBeNull();
  });

  it('renders the API quotes and the totalCount returned by the API', async () => {
    await createWith(page(sample, 57));

    expect(renderedAuthors()).toEqual(['— Ada Lovelace', '— Grace Hopper', '— Alan Turing']);
    expect(testId('total-count')?.textContent?.trim()).toBe('57');
  });

  it('recomputes the filtered list when the search-term signal changes', async () => {
    await createWith(page(sample));
    expect(ids()).toEqual([1, 2, 3]);

    search('hopper'); // author match
    expect(ids()).toEqual([2]);

    search('DISTANCE'); // text match, case-insensitive
    expect(ids()).toEqual([3]);

    await fixture.whenStable();
    expect(renderedAuthors()).toEqual(['— Alan Turing']);
  });

  it('recomputes the filtered list when the quotes are reloaded', async () => {
    await createWith(page(sample));
    search('ada');
    expect(ids()).toEqual([1]);

    // Only the quotes change; the search term stays "ada".
    component.load();
    expectQuotesRequest().flush(
      page([...sample, { id: 4, author: 'Adam Smith', text: 'Labour was the first price.' }]),
    );
    expect(component.searchTerm()).toBe('ada');
    expect(ids()).toEqual([1, 4]);

    component.load();
    expectQuotesRequest().flush(page([{ id: 5, author: 'Someone', text: 'Nothing relevant.' }]));
    expect(ids()).toEqual([]);

    await fixture.whenStable();
    expect(component.viewState()).toBe('no-results');
    expect(testId('state-no-results')).not.toBeNull();
  });

  it('typing in the search box updates the search-term signal', async () => {
    await createWith(page(sample));
    const input = el.querySelector<HTMLInputElement>('input[type="search"]')!;

    input.value = 'turing';
    input.dispatchEvent(new Event('input'));
    await fixture.whenStable();

    expect(component.searchTerm()).toBe('turing');
    expect(renderedAuthors()).toEqual(['— Alan Turing']);
  });

  it('shows the empty state when the API returns no quotes', async () => {
    await createWith(page([], 0));

    expect(component.quotes()).toEqual([]);
    expect(component.filteredQuotes()).toEqual([]);
    expect(component.viewState()).toBe('empty');
    expect(testId('state-empty')).not.toBeNull();
    expect(testId('quote-list')).toBeNull();
    expect(testId('total-count')?.textContent?.trim()).toBe('0');
  });

  it('distinguishes "no search results" from an empty API result', async () => {
    await createWith(page(sample));
    search('no such quote');
    await fixture.whenStable();

    expect(component.viewState()).toBe('no-results');
    expect(testId('state-empty')).toBeNull();
    expect(testId('state-no-results')?.textContent).toContain('no such quote');
  });

  it('shows the error state and recovers on retry', async () => {
    fixture = TestBed.createComponent(QuotesDashboard);
    component = fixture.componentInstance;
    el = fixture.nativeElement;
    fixture.detectChanges();

    expectQuotesRequest().flush('boom', { status: 500, statusText: 'Internal Server Error' });
    await fixture.whenStable();

    expect(component.viewState()).toBe('error');
    expect(testId('state-error')?.textContent).toContain('500');

    testId('state-error')!.querySelector('button')!.click();
    expect(component.viewState()).toBe('loading');
    expectQuotesRequest().flush(page(sample));
    await fixture.whenStable();

    expect(component.viewState()).toBe('results');
    expect(renderedAuthors().length).toBe(3);
  });

  it('describes HTTP 500 as an internal server error, not a connectivity problem', async () => {
    fixture = TestBed.createComponent(QuotesDashboard);
    component = fixture.componentInstance;
    el = fixture.nativeElement;
    fixture.detectChanges();

    expectQuotesRequest().flush('boom', { status: 500, statusText: 'Internal Server Error' });
    await fixture.whenStable();

    expect(component.errorMessage()).toBe(
      'The Quotes API returned 500 Internal Server Error. The server hit an internal error while handling the request.',
    );
    expect(component.errorMessage()).not.toContain('running');
  });

  it.each([
    [400, { errors: { page: ['Page must be greater than zero.'] } }, 'Page must be greater than zero.'],
    [
      503,
      null,
      'The Quotes API returned 503 Status. The server is temporarily unable to handle the request.',
    ],
  ])('shows the mapped message for HTTP %i', async (status, body, message) => {
    fixture = TestBed.createComponent(QuotesDashboard);
    el = fixture.nativeElement;
    fixture.detectChanges();

    expectQuotesRequest().flush(body, { status, statusText: 'Status' });
    await fixture.whenStable();

    expect(testId('state-error')?.querySelector('p')?.textContent).toBe(message);
  });

  it('persists the search term to localStorage via effect() and restores it', async () => {
    await createWith(page(sample));

    search('grace');
    await fixture.whenStable();
    expect(localStorage.getItem(SEARCH_TERM_STORAGE_KEY)).toBe('grace');

    component.clearSearch();
    await fixture.whenStable();
    expect(localStorage.getItem(SEARCH_TERM_STORAGE_KEY)).toBeNull();

    localStorage.setItem(SEARCH_TERM_STORAGE_KEY, 'turing');
    fixture.destroy();
    await createWith(page(sample));
    expect(component.searchTerm()).toBe('turing');
    expect(ids()).toEqual([3]);
  });

  it('reloads the list when the create form saves a quote', async () => {
    sessionStorage.setItem(
      AUTH_STORAGE_KEY,
      JSON.stringify({ accessToken: 'access-1', refreshToken: 'refresh-1' }),
    );
    await createWith(page(sample));
    const setValue = (selector: string, value: string) => {
      const field = el.querySelector<HTMLInputElement | HTMLTextAreaElement>(selector)!;
      field.value = value;
      field.dispatchEvent(new Event('input'));
    };
    const saved: Quote = { id: 4, author: 'Edsger Dijkstra', text: 'Simplicity is prerequisite.' };
    setValue('#create-quote-author', saved.author);
    setValue('#create-quote-text', saved.text);
    el.querySelector<HTMLButtonElement>('app-create-quote-form button')!.click();

    http.expectOne({ method: 'POST', url: '/api/quotes' }).flush(saved);
    expectQuotesRequest().flush(page([...sample, saved]));
    await fixture.whenStable();

    expect(renderedAuthors()).toContain('— Edsger Dijkstra');
    expect(testId('total-count')?.textContent?.trim()).toBe('4');
  });

  it('pages through results using totalCount', async () => {
    await createWith(page(sample, PAGE_SIZE + 1));
    expect(component.totalPages()).toBe(2);

    el.querySelector<HTMLButtonElement>('.pager button:last-of-type')!.click();
    expectQuotesRequest(2).flush(page([{ id: 21, author: 'Last', text: 'Quote' }], PAGE_SIZE + 1, 2));
    await fixture.whenStable();

    expect(component.page()).toBe(2);
    expect(component.hasNextPage()).toBe(false);
    expect(renderedAuthors()).toEqual(['— Last']);
  });

  it('shows the last page when the requested page no longer exists', async () => {
    await createWith(page(sample, 21));
    expect(component.totalCount()).toBe(21);
    el.querySelector<HTMLButtonElement>('.pager button:last-of-type')!.click();

    // The only quote on page 2 was deleted after page 1 loaded, so 20 quotes remain on one page.
    expectQuotesRequest(2).flush(page([], 20, 2));
    await fixture.whenStable();
    expect(testId('state-empty')).toBeNull(); // there are still quotes to show

    // Nothing from the invalid page is published: the total stays unset until recovery responds.
    const recovery = expectQuotesRequest(1);
    expect(component.status()).toBe('loading');
    expect(component.totalCount()).toBe(0);

    // The list on page 1 changed too, so these quotes can only come from the recovery request.
    recovery.flush(page([sample[2], sample[1]], 20));
    await fixture.whenStable();
    expect(component.page()).toBe(1);
    expect(component.totalCount()).toBe(20);
    expect(testId('total-count')?.textContent?.trim()).toBe('20');
    expect(renderedIds()).toEqual([3, 2]);
    expect(renderedAuthors()).toEqual(['— Alan Turing', '— Grace Hopper']);
    expect(testId('state-empty')).toBeNull();
  });

  describe('account controls', () => {
    const account = () => testId('account')!;

    it('links to the login page and still loads quotes when signed out', async () => {
      await createWith(page(sample));

      expect(account().querySelector('a')?.getAttribute('href')).toBe('/login');
      expect(account().querySelector('button')).toBeNull();
      expect(renderedAuthors().length).toBe(3);
    });

    it('shows the status and logs out when signed in', async () => {
      sessionStorage.setItem(
        AUTH_STORAGE_KEY,
        JSON.stringify({ accessToken: 'access-1', refreshToken: 'refresh-1' }),
      );
      await createWith(page(sample));
      document.body.appendChild(el); // focus() only works on attached elements
      expect(account().textContent).toContain('Logged in');
      expect(account().querySelector('a')).toBeNull();

      account().querySelector('button')!.click();
      http.expectOne('/api/auth/logout').flush(null);
      await fixture.whenStable();

      expect(account().textContent).not.toContain('Logged in');
      expect(document.activeElement).toBe(account().querySelector('a'));
      expect(renderedAuthors().length).toBe(3);
      el.remove();
    });
  });

  describe('quote detail', () => {
    const expectDetailRequest = (id: number): TestRequest => http.expectOne(`/api/quotes/${id}`);

    async function select(id: number): Promise<void> {
      el.querySelector<HTMLButtonElement>(`[data-testid="select-quote-${id}"]`)!.click();
      await fixture.whenStable();
    }

    const detailText = () => testId('quote-detail')?.textContent ?? '';

    it('shows a placeholder and makes no detail request until a quote is selected', async () => {
      await createWith(page(sample));

      expect(component.selectedQuoteId()).toBeNull();
      expect(component.selectedQuote()).toBeNull();
      expect(component.detailLoading()).toBe(false);
      expect(testId('detail-empty')).not.toBeNull();
      // afterEach → http.verify() proves no GET /api/quotes/{id} was issued.
    });

    it('loads the selected quote from GET /api/quotes/{id}', async () => {
      await createWith(page(sample));

      await select(2);
      const req = expectDetailRequest(2);
      expect(req.request.method).toBe('GET');
      expect(component.selectedQuoteId()).toBe(2);
      expect(component.detailLoading()).toBe(true);
      expect(testId('detail-loading')?.textContent).toContain('#2');

      req.flush(sample[1]);
      await fixture.whenStable();

      expect(component.detailLoading()).toBe(false);
      expect(component.detailError()).toBe('');
      expect(component.selectedQuote()).toEqual(sample[1]);
      expect(testId('detail-quote')?.textContent).toContain('A ship in port is safe');
      expect(testId('detail-quote')?.textContent).toContain('Grace Hopper');

      const selectedButton = el.querySelector('[data-testid="select-quote-2"]')!;
      expect(selectedButton.getAttribute('aria-pressed')).toBe('true');
      expect(selectedButton.closest('.quote-card')?.classList).toContain('selected');
    });

    it('shows a not-found message on HTTP 404 and keeps the list usable', async () => {
      await createWith(page(sample));

      await select(2);
      expectDetailRequest(2).flush(null, { status: 404, statusText: 'Not Found' });
      await fixture.whenStable();

      expect(component.detailLoading()).toBe(false);
      expect(component.selectedQuote()).toBeNull();
      expect(component.detailError()).toBe('Quote #2 was not found. It may have been deleted.');
      expect(testId('detail-error')?.getAttribute('role')).toBe('alert');
      expect(detailText()).toContain('Quote #2 was not found');
      expect(component.viewState()).toBe('results');

      // The selection stream survives the error: another quote still loads.
      await select(3);
      expectDetailRequest(3).flush(sample[2]);
      await fixture.whenStable();
      expect(component.detailError()).toBe('');
      expect(component.selectedQuote()).toEqual(sample[2]);
    });

    it('shows a server-error message and recovers on retry', async () => {
      await createWith(page(sample));

      await select(1);
      expectDetailRequest(1).flush('boom', { status: 500, statusText: 'Internal Server Error' });
      await fixture.whenStable();

      expect(component.selectedQuote()).toBeNull();
      expect(component.detailError()).toContain('Could not load quote #1.');
      expect(component.detailError()).toContain('500 Internal Server Error');

      testId('detail-error')!.querySelector('button')!.click(); // Retry
      await fixture.whenStable();
      expect(component.detailLoading()).toBe(true);
      expect(component.detailError()).toBe('');

      expectDetailRequest(1).flush(sample[0]);
      await fixture.whenStable();
      expect(component.selectedQuote()).toEqual(sample[0]);
      expect(testId('detail-quote')).not.toBeNull();
    });

    it('shows a connectivity message when the API cannot be reached', async () => {
      await createWith(page(sample));

      await select(1);
      expectDetailRequest(1).error(new ProgressEvent('error'), { status: 0 });
      await fixture.whenStable();

      expect(component.detailError()).toContain('Could not reach the Quotes API');
    });

    it('replaces the detail when a different quote is selected', async () => {
      await createWith(page(sample));

      await select(1);
      expectDetailRequest(1).flush(sample[0]);
      await fixture.whenStable();
      expect(component.selectedQuote()).toEqual(sample[0]);

      await select(3);
      // The previous quote is not shown while the new one loads.
      expect(component.selectedQuote()).toBeNull();
      expect(testId('detail-loading')).not.toBeNull();
      expect(detailText()).not.toContain('Ada Lovelace');

      expectDetailRequest(3).flush(sample[2]);
      await fixture.whenStable();

      expect(component.selectedQuoteId()).toBe(3);
      expect(component.selectedQuote()).toEqual(sample[2]);
      expect(detailText()).toContain('Alan Turing');
      expect(el.querySelector('[data-testid="select-quote-1"]')!.getAttribute('aria-pressed')).toBe('false');
      expect(el.querySelector('[data-testid="select-quote-3"]')!.getAttribute('aria-pressed')).toBe('true');
    });

    it('cancels the in-flight request for A when B is selected before A responds', async () => {
      await createWith(page(sample));

      await select(1); // Quote A
      const requestA = expectDetailRequest(1);
      await select(3); // Quote B, before A has responded
      const requestB = expectDetailRequest(3);

      // switchMap unsubscribed from A, which cancels the underlying HTTP request.
      expect(requestA.cancelled).toBe(true);
      expect(requestB.cancelled).toBe(false);

      requestB.flush(sample[2]);
      await fixture.whenStable();

      // A cancelled request can no longer deliver a response at all.
      expect(() => requestA.flush(sample[0])).toThrow();
      expect(component.selectedQuoteId()).toBe(3);
      expect(component.selectedQuote()).toEqual(sample[2]);
      expect(detailText()).toContain('Alan Turing');
      expect(detailText()).not.toContain('Ada Lovelace');
    });

    it('closing the detail clears the selection and cancels a pending request', async () => {
      await createWith(page(sample));

      await select(2);
      const req = expectDetailRequest(2);
      component.clearSelection();
      await fixture.whenStable();

      expect(req.cancelled).toBe(true);
      expect(component.selectedQuoteId()).toBeNull();
      expect(component.detailLoading()).toBe(false);
      expect(testId('detail-empty')).not.toBeNull();
    });

    it('cancels pending list and detail requests when the dashboard is destroyed', async () => {
      await createWith(page(sample));

      await select(2);
      const detailRequest = expectDetailRequest(2);
      component.load();
      const listRequest = expectQuotesRequest();
      expect(listRequest.cancelled).toBe(false);
      expect(detailRequest.cancelled).toBe(false);

      fixture.destroy();
      expect(listRequest.cancelled).toBe(true);
      expect(detailRequest.cancelled).toBe(true);
    });

    it('keeps search and pagination working while a quote is selected', async () => {
      await createWith(page(sample, PAGE_SIZE + 1));

      await select(1);
      expectDetailRequest(1).flush(sample[0]);
      await fixture.whenStable();

      search('turing');
      await fixture.whenStable();
      expect(ids()).toEqual([3]);
      expect(component.selectedQuote()).toEqual(sample[0]); // detail is independent of the filter

      component.clearSearch();
      el.querySelector<HTMLButtonElement>('.pager button:last-of-type')!.click();
      expectQuotesRequest(2).flush(page([{ id: 21, author: 'Last', text: 'Quote' }], PAGE_SIZE + 1, 2));
      await fixture.whenStable();

      expect(component.page()).toBe(2);
      expect(renderedAuthors()).toEqual(['— Last']);
      expect(component.selectedQuote()).toEqual(sample[0]);
      expect(detailText()).toContain('Ada Lovelace');
    });
  });
});

/**
 * HttpTestingController refuses to flush a cancelled request, so this suite stubs the service with
 * Subjects that stay able to emit. It proves a late response for an earlier selection is ignored
 * even if the transport delivers it anyway.
 */
describe('QuotesDashboard stale detail responses', () => {
  let fixture: ComponentFixture<QuotesDashboard>;
  let component: QuotesDashboard;
  let pending: Map<number, Subject<Quote>>;

  beforeEach(async () => {
    localStorage.clear();
    sessionStorage.clear();
    pending = new Map();
    const stub: Pick<QuotesApiService, 'getQuotes' | 'getQuoteById'> = {
      getQuotes: (): Observable<QuotePage> => of(page(sample)),
      getQuoteById: (id: number): Observable<Quote> => {
        const response = new Subject<Quote>();
        pending.set(id, response);
        return response;
      },
    };
    TestBed.configureTestingModule({
      imports: [QuotesDashboard],
      providers: [provideRouter([]), { provide: QuotesApiService, useValue: stub }],
    });
    fixture = TestBed.createComponent(QuotesDashboard);
    component = fixture.componentInstance;
    fixture.detectChanges();
    await fixture.whenStable();
  });

  it("ignores A's late response after B was selected", async () => {
    component.selectQuote(1); // A
    component.selectQuote(3); // B
    const responseA = pending.get(1)!;
    const responseB = pending.get(3)!;
    expect(responseA.observed).toBe(false); // unsubscribed by switchMap

    responseA.next(sample[0]); // A arrives first, while B is still loading
    expect(component.selectedQuote()).toBeNull();
    expect(component.detailLoading()).toBe(true);

    responseB.next(sample[2]);
    responseB.complete();
    expect(component.selectedQuote()).toEqual(sample[2]);

    responseA.next(sample[0]); // A arrives after B
    responseA.error(new Error('late failure'));
    await fixture.whenStable();

    expect(component.selectedQuoteId()).toBe(3);
    expect(component.selectedQuote()).toEqual(sample[2]);
    expect(component.detailError()).toBe('');
    expect(fixture.nativeElement.querySelector('[data-testid="quote-detail"]').textContent).toContain(
      'Alan Turing',
    );
  });
});
