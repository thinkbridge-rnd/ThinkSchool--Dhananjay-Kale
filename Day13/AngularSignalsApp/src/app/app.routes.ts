import { Routes } from '@angular/router';

import { Login } from './login/login';
import { QuotesDashboard } from './quotes-dashboard/quotes-dashboard';
import { SignalQuoteForm } from './signal-quote-form/signal-quote-form';

export const routes: Routes = [
  { path: '', component: QuotesDashboard, title: 'Quotes Dashboard' },
  { path: 'login', component: Login, title: 'Log in | Quotes Dashboard' },
  {
    path: 'signal-quote-form',
    component: SignalQuoteForm,
    title: 'Create a quote (Signal Forms) | Quotes Dashboard',
  },
  { path: '**', redirectTo: '' },
];
