import { Routes } from '@angular/router';

import { Login } from './login/login';
import { QuotesDashboard } from './quotes-dashboard/quotes-dashboard';

export const routes: Routes = [
  { path: '', component: QuotesDashboard, title: 'Quotes Dashboard' },
  { path: 'login', component: Login, title: 'Log in | Quotes Dashboard' },
  { path: '**', redirectTo: '' },
];
