import { Routes } from '@angular/router';

import { quoteDetailResolver, quoteListResolver } from './quotes.resolvers';

/** Loaded on demand by app.routes.ts. Public, like the GET endpoints it uses. */
export const quotesBrowserRoutes: Routes = [
  {
    path: '',
    pathMatch: 'full',
    title: 'Quotes | Quotes Dashboard',
    loadComponent: () => import('./quote-list').then((m) => m.QuoteList),
    resolve: { result: quoteListResolver },
    // By default, a new ?page= or a retry of the same URL would not load the data again.
    runGuardsAndResolvers: 'always',
  },
  {
    path: ':id',
    title: 'Quote details | Quotes Dashboard',
    loadComponent: () => import('./quote-detail').then((m) => m.QuoteDetail),
    resolve: { result: quoteDetailResolver },
    runGuardsAndResolvers: 'always',
  },
];
