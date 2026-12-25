import { Location, ViewportScroller } from '@angular/common';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { provideLocationMocks } from '@angular/common/testing';
import { ApplicationRef } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { Router } from '@angular/router';

import { App } from '../app';
import { appConfig } from '../app.config';

/** Bootstraps the app, because the router only starts managing scrolling then. */
describe('scroll position in the quotes browser', () => {
  it('opens a new page at the top and restores the position on browser Back', async () => {
    sessionStorage.clear();
    const root = document.body.appendChild(document.createElement('app-root'));
    TestBed.configureTestingModule({
      providers: [...appConfig.providers, provideHttpClientTesting(), provideLocationMocks()],
    });
    const http = TestBed.inject(HttpTestingController);
    const router = TestBed.inject(Router);
    const scroller = TestBed.inject(ViewportScroller);
    const scrollTo = vi.spyOn(scroller, 'scrollToPosition').mockImplementation(() => {});
    const position = vi.spyOn(scroller, 'getScrollPosition').mockReturnValue([0, 0]);

    async function answer(page: number): Promise<void> {
      const request = await vi.waitFor(() => http.expectOne(`/api/quotes?page=${page}&size=20`));
      request.flush({ items: [], page, size: 20, totalCount: 45 });
      await vi.waitFor(() => expect(router.currentNavigation()).toBeNull());
    }

    try {
      TestBed.inject(ApplicationRef).bootstrap(App);
      await answer(1); // the dashboard's own list
      void router.navigateByUrl('/quotes?page=1');
      await answer(1);

      position.mockReturnValue([0, 638]); // the user scrolls down to the pager
      scrollTo.mockClear();
      void router.navigateByUrl('/quotes?page=2');
      await answer(2);
      await vi.waitFor(() => expect(scrollTo.mock.lastCall?.[0]).toEqual([0, 0]));

      TestBed.inject(Location).back();
      await answer(1);
      await vi.waitFor(() => expect(scrollTo.mock.lastCall?.[0]).toEqual([0, 638]));
    } finally {
      root.remove();
    }
  });
});
