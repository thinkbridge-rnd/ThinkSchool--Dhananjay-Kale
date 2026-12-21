import { Routes } from '@angular/router';

import { QuotesDashboard } from './quotes-dashboard/quotes-dashboard';

export const routes: Routes = [
  { path: '', component: QuotesDashboard, title: 'Quotes Dashboard' },
  { path: '**', redirectTo: '' },
];
