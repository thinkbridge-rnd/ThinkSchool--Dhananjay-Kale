import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, TestRequest, provideHttpClientTesting } from '@angular/common/http/testing';
import { isStandalone } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';

import { Quote, QuotePage } from '../quotes/quote.model';
import { PAGE_SIZE, QuotesDashboard, SEARCH_TERM_STORAGE_KEY } from './quotes-dashboard';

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
  const testId = (id: string) => el.querySelector(`[data-testid="${id}"]`);

  beforeEach(() => {
    localStorage.clear();
    TestBed.configureTestingModule({
      imports: [QuotesDashboard],
      providers: [provideHttpClient(), provideHttpClientTesting()],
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

    component.searchTerm.set('hopper'); // author match
    expect(ids()).toEqual([2]);

    component.searchTerm.set('DISTANCE'); // text match, case-insensitive
    expect(ids()).toEqual([3]);

    await fixture.whenStable();
    expect(renderedAuthors()).toEqual(['— Alan Turing']);
  });

  it('recomputes the filtered list when the quotes signal changes independently', async () => {
    await createWith(page(sample));
    component.searchTerm.set('ada');
    expect(ids()).toEqual([1]);

    // Only the quotes signal changes; the search term stays "ada".
    component.quotes.set([
      ...sample,
      { id: 4, author: 'Adam Smith', text: 'Labour was the first price.' },
    ]);
    expect(component.searchTerm()).toBe('ada');
    expect(ids()).toEqual([1, 4]);

    component.quotes.set([{ id: 5, author: 'Someone', text: 'Nothing relevant.' }]);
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
    component.searchTerm.set('no such quote');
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

  it('persists the search term to localStorage via effect() and restores it', async () => {
    await createWith(page(sample));

    component.searchTerm.set('grace');
    await fixture.whenStable();
    expect(localStorage.getItem(SEARCH_TERM_STORAGE_KEY)).toBe('grace');

    component.searchTerm.set('');
    await fixture.whenStable();
    expect(localStorage.getItem(SEARCH_TERM_STORAGE_KEY)).toBeNull();

    localStorage.setItem(SEARCH_TERM_STORAGE_KEY, 'turing');
    fixture.destroy();
    await createWith(page(sample));
    expect(component.searchTerm()).toBe('turing');
    expect(ids()).toEqual([3]);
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
});
