import { provideHttpClient, withInterceptors } from '@angular/common/http';
import {
  HttpTestingController,
  TestRequest,
  provideHttpClientTesting,
} from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { Subject } from 'rxjs';

import { errorInterceptor } from '../core/http/interceptors/error.interceptor';
import { Quote, QuotePage } from '../quotes/quote.model';
import { QuotesApiService } from '../quotes/quotes-api.service';
import { PAGE_SIZE, QuotesStateService, SEARCH_TERM_STORAGE_KEY } from './quotes-state.service';

const SERVER_ERROR = { status: 500, statusText: 'Internal Server Error' };

const quote = (id: number): Quote => ({ id, author: `Author ${id}`, text: `Text ${id}` });

function pageOf(page: number, ids: number[], totalCount: number): QuotePage {
  return { items: ids.map(quote), page, size: PAGE_SIZE, totalCount };
}

describe('QuotesStateService', () => {
  let state: QuotesStateService;
  let http: HttpTestingController;

  const pageRequest = (page: number): TestRequest =>
    http.expectOne(`/api/quotes?page=${page}&size=${PAGE_SIZE}`);
  const detailRequest = (id: number): TestRequest => http.expectOne(`/api/quotes/${id}`);
  const ids = () => state.filteredQuotes().map((q) => q.id);

  function loadPage(page: number, quoteIds: number[], totalCount: number): void {
    state.load(page);
    pageRequest(page).flush(pageOf(page, quoteIds, totalCount));
  }

  beforeEach(() => {
    localStorage.clear();
    TestBed.configureTestingModule({
      providers: [
        QuotesStateService,
        provideHttpClient(withInterceptors([errorInterceptor])),
        provideHttpClientTesting(),
      ],
    });
    state = TestBed.inject(QuotesStateService);
    http = TestBed.inject(HttpTestingController);
  });

  // Also proves that a test caused no request it did not expect.
  afterEach(() => http.verify());

  describe('list', () => {
    it('starts in the loading state without sending a request', () => {
      expect(state.viewState()).toBe('loading');
      expect(state.page()).toBe(1);
      expect(state.quotes()).toEqual([]);
      expect(state.selectedQuoteId()).toBeNull();
      expect(state.detailLoading()).toBe(false);
    });

    it('exposes the loaded page', () => {
      state.load();
      expect(state.status()).toBe('loading');

      pageRequest(1).flush(pageOf(1, [1, 2], 45));
      expect(state.viewState()).toBe('results');
      expect(state.quotes()).toEqual([quote(1), quote(2)]);
      expect(state.totalCount()).toBe(45);
      expect(state.totalPages()).toBe(3);
    });

    it('reports an empty first page as empty', () => {
      loadPage(1, [], 0);
      expect(state.viewState()).toBe('empty');
      expect(state.totalPages()).toBe(1);
    });

    it('reports a failure and recovers when the page is loaded again', () => {
      state.load(2);
      pageRequest(2).flush(null, SERVER_ERROR);
      expect(state.viewState()).toBe('error');
      expect(state.errorMessage()).toContain('500 Internal Server Error');

      state.load();
      expect(state.viewState()).toBe('loading');
      expect(state.errorMessage()).toBe('');
      pageRequest(2).flush(pageOf(2, [21], 21));
      expect(ids()).toEqual([21]);
    });

    it('stays within the first and last page', () => {
      loadPage(1, [1], PAGE_SIZE + 1);
      expect([state.hasPreviousPage(), state.hasNextPage()]).toEqual([false, true]);
      state.previousPage(); // no request

      state.nextPage();
      pageRequest(2).flush(pageOf(2, [21], PAGE_SIZE + 1));
      expect(state.page()).toBe(2);
      expect([state.hasPreviousPage(), state.hasNextPage()]).toEqual([true, false]);
      state.nextPage(); // no request

      state.previousPage();
      pageRequest(1).flush(pageOf(1, [1], PAGE_SIZE + 1));
      expect(state.page()).toBe(1);
    });

    it('filters without a request and applies the term to the next page', () => {
      loadPage(1, [1, 2], PAGE_SIZE + 2);
      state.setSearchTerm('AUTHOR 2');
      expect(ids()).toEqual([2]);

      loadPage(2, [30, 22], PAGE_SIZE + 2);
      expect(ids()).toEqual([22]);

      state.setSearchTerm('nothing');
      expect(state.viewState()).toBe('no-results');
      state.setSearchTerm('');
      expect(ids()).toEqual([30, 22]);
    });

    it('saves the search term, and removes it when cleared', () => {
      state.setSearchTerm('ada');
      TestBed.tick();
      expect(localStorage.getItem(SEARCH_TERM_STORAGE_KEY)).toBe('ada');

      state.setSearchTerm('');
      TestBed.tick();
      expect(localStorage.getItem(SEARCH_TERM_STORAGE_KEY)).toBeNull();
    });
  });

  describe('when the requested page no longer exists', () => {
    it('loads the last page that does', () => {
      state.load(4);
      pageRequest(4).flush(pageOf(4, [], 2 * PAGE_SIZE));
      expect(state.viewState()).toBe('loading'); // never shows the empty state in between

      pageRequest(2).flush(pageOf(2, [21, 22], 2 * PAGE_SIZE));
      expect(state.page()).toBe(2);
      expect(ids()).toEqual([21, 22]);
    });

    it('returns to page 1 when every quote is gone', () => {
      loadPage(2, [], 0);
      pageRequest(1).flush(pageOf(1, [], 0));
      expect(state.page()).toBe(1);
      expect(state.viewState()).toBe('empty');
    });

    it.each([
      ['still claims that page exists', 2 * PAGE_SIZE],
      ['reports fewer pages again', PAGE_SIZE],
    ])('recovers only once per load if the API %s', (_, secondTotal) => {
      loadPage(3, [], 2 * PAGE_SIZE);
      pageRequest(2).flush(pageOf(2, [], secondTotal));
      http.expectNone(() => true);
      expect(state.viewState()).toBe('empty');
      expect(state.page()).toBe(2);
    });

    it('does not request an empty page again if the API says it exists', () => {
      loadPage(2, [], 2 * PAGE_SIZE);
      expect(state.viewState()).toBe('empty');
    });

    it('retries the last page if loading it fails', () => {
      loadPage(3, [], 2 * PAGE_SIZE);
      pageRequest(2).flush(null, SERVER_ERROR);
      expect(state.viewState()).toBe('error');

      state.load();
      pageRequest(2).flush(pageOf(2, [21], 2 * PAGE_SIZE));
      expect(ids()).toEqual([21]);
    });

    it('drops the recovery when another page is requested', () => {
      loadPage(3, [], 2 * PAGE_SIZE);
      const recovery = pageRequest(2);
      loadPage(1, [1], 2 * PAGE_SIZE);
      expect(recovery.cancelled).toBe(true);
      expect(state.page()).toBe(1);
      expect(ids()).toEqual([1]);
    });
  });

  describe('detail', () => {
    it('loads a quote, and clears it', () => {
      state.selectQuote(7);
      expect(state.selectedQuoteId()).toBe(7);
      expect(state.detailLoading()).toBe(true);

      detailRequest(7).flush(quote(7));
      expect(state.detailLoading()).toBe(false);
      expect(state.selectedQuote()).toEqual(quote(7));

      state.clearSelection();
      expect(state.selectedQuoteId()).toBeNull();
      expect(state.selectedQuote()).toBeNull();
    });

    it('reports a failure and recovers on retry', () => {
      state.selectQuote(7);
      detailRequest(7).flush(null, { status: 404, statusText: 'Not Found' });
      expect(state.detailError()).toBe('Quote #7 was not found. It may have been deleted.');
      expect(state.selectedQuoteId()).toBe(7);

      state.retryDetail();
      expect(state.detailError()).toBe('');
      detailRequest(7).flush(quote(7));
      expect(state.selectedQuote()).toEqual(quote(7));
    });

    it('cancels a pending request when the selection is cleared', () => {
      state.selectQuote(7);
      const request = detailRequest(7);
      state.clearSelection();
      expect(request.cancelled).toBe(true);
      expect(state.detailLoading()).toBe(false);
    });
  });

  describe('overlapping requests', () => {
    it('cancels the earlier page request', () => {
      state.load(1);
      const first = pageRequest(1);
      state.load(2);
      const second = pageRequest(2);
      expect(first.cancelled).toBe(true);

      second.flush(pageOf(2, [21], 21));
      expect(state.page()).toBe(2);
      expect(ids()).toEqual([21]);
    });

    it('cancels the earlier detail request', () => {
      state.selectQuote(1);
      const first = detailRequest(1);
      state.selectQuote(2);
      const second = detailRequest(2);
      expect(first.cancelled).toBe(true);

      second.flush(quote(2));
      expect(state.selectedQuote()).toEqual(quote(2));
    });

    it('keeps a loaded detail when the list fails', () => {
      state.load();
      state.selectQuote(1);
      const list = pageRequest(1);
      detailRequest(1).flush(quote(1));
      list.flush(null, SERVER_ERROR);

      expect(state.viewState()).toBe('error');
      expect(state.selectedQuote()).toEqual(quote(1));
      expect(state.detailError()).toBe('');
    });

    it('keeps a loaded list when the detail fails', () => {
      state.load();
      state.selectQuote(1);
      const detail = detailRequest(1);
      pageRequest(1).flush(pageOf(1, [1, 2], 2));
      detail.flush(null, SERVER_ERROR);

      expect(state.detailError()).toContain('Could not load quote #1.');
      expect(state.viewState()).toBe('results');
      expect(state.errorMessage()).toBe('');
      expect(ids()).toEqual([1, 2]);
    });

    it('cancels both requests when the service is destroyed', () => {
      state.load();
      state.selectQuote(1);
      const requests = [pageRequest(1), detailRequest(1)];
      expect(requests.map((r) => r.cancelled)).toEqual([false, false]);

      TestBed.resetTestingModule(); // destroys the injector that holds the service
      expect(requests.map((r) => r.cancelled)).toEqual([true, true]);
    });
  });
});

/**
 * HttpTestingController cannot answer a cancelled request, so this suite stubs the API with
 * Subjects that can still emit. It proves that late responses are ignored even if they arrive.
 */
describe('QuotesStateService with out-of-order responses', () => {
  let state: QuotesStateService;
  let pages: Map<number, Subject<QuotePage>>;
  let details: Map<number, Subject<Quote>>;

  function pending<T>(requests: Map<number, Subject<T>>, key: number): Subject<T> {
    const response = new Subject<T>();
    requests.set(key, response);
    return response;
  }

  beforeEach(() => {
    localStorage.clear();
    pages = new Map();
    details = new Map();
    const api: Pick<QuotesApiService, 'getQuotes' | 'getQuoteById'> = {
      getQuotes: (page = 1) => pending(pages, page),
      getQuoteById: (id) => pending(details, id),
    };
    TestBed.configureTestingModule({
      providers: [QuotesStateService, { provide: QuotesApiService, useValue: api }],
    });
    state = TestBed.inject(QuotesStateService);
  });

  it('ignores a late response for an earlier page', () => {
    state.load(1);
    state.load(2);

    pages.get(1)!.next(pageOf(1, [1], 21)); // before page 2 responds
    expect(state.viewState()).toBe('loading');

    pages.get(2)!.next(pageOf(2, [21], 21));
    pages.get(1)!.next(pageOf(1, [1], 21)); // after page 2 responded
    pages.get(1)!.error(new Error('late failure'));

    expect(state.page()).toBe(2);
    expect(state.viewState()).toBe('results');
    expect(state.quotes()).toEqual([quote(21)]);
  });

  it('ignores a late response for an earlier selection', () => {
    state.selectQuote(1);
    state.selectQuote(2);

    details.get(1)!.next(quote(1));
    expect(state.selectedQuoteId()).toBe(2);
    expect(state.detailLoading()).toBe(true);

    details.get(2)!.next(quote(2));
    details.get(1)!.next(quote(1));
    details.get(1)!.error(new Error('late failure'));

    expect(state.selectedQuote()).toEqual(quote(2));
    expect(state.detailError()).toBe('');
  });
});
