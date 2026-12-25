import { Routes } from '@angular/router';

import { Login } from './login/login';
import { authGuard } from './quotes-browser/auth.guard';
import { QuotesDashboard } from './quotes-dashboard/quotes-dashboard';
import { SignalQuoteForm } from './signal-quote-form/signal-quote-form';

export const routes: Routes = [
  { path: '', component: QuotesDashboard, title: 'Quotes Dashboard' },
  { path: 'login', component: Login, title: 'Log in | Quotes Dashboard' },
  {
    path: 'quotes',
    loadChildren: () =>
      import('./quotes-browser/quotes-browser.routes').then((m) => m.quotesBrowserRoutes),
  },
  {
    path: 'signal-quote-form',
    component: SignalQuoteForm,
    canActivate: [authGuard],
    title: 'Create a quote (Signal Forms) | Quotes Dashboard',
  },
  { path: '**', redirectTo: '' },
];
