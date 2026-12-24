import {
  ChangeDetectionStrategy,
  Component,
  ElementRef,
  Injector,
  OnInit,
  afterNextRender,
  inject,
  viewChild,
} from '@angular/core';
import { RouterLink } from '@angular/router';

import { AuthService } from '../auth/auth.service';
import { CreateQuoteForm } from '../create-quote-form/create-quote-form';
import { QuotesStateService } from '../quotes-state-management/quotes-state.service';

/** Shows the state held by its own `QuotesStateService` and passes user actions to it. */
@Component({
  selector: 'app-quotes-dashboard',
  imports: [CreateQuoteForm, RouterLink],
  providers: [QuotesStateService],
  templateUrl: './quotes-dashboard.html',
  styleUrl: './quotes-dashboard.css',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class QuotesDashboard implements OnInit {
  private readonly state = inject(QuotesStateService);
  private readonly auth = inject(AuthService);
  private readonly injector = inject(Injector);
  private readonly loginLink = viewChild<ElementRef<HTMLAnchorElement>>('loginLink');

  readonly isAuthenticated = this.auth.isAuthenticated;

  // --- List state (read-only) -----------------------------------------------
  readonly quotes = this.state.quotes;
  readonly searchTerm = this.state.searchTerm;
  readonly filteredQuotes = this.state.filteredQuotes;
  readonly page = this.state.page;
  readonly totalCount = this.state.totalCount;
  readonly totalPages = this.state.totalPages;
  readonly hasPreviousPage = this.state.hasPreviousPage;
  readonly hasNextPage = this.state.hasNextPage;
  readonly status = this.state.status;
  readonly errorMessage = this.state.errorMessage;
  readonly viewState = this.state.viewState;

  // --- Detail state (read-only) ---------------------------------------------
  readonly selectedQuoteId = this.state.selectedQuoteId;
  readonly selectedQuote = this.state.selectedQuote;
  readonly detailLoading = this.state.detailLoading;
  readonly detailError = this.state.detailError;

  ngOnInit(): void {
    this.load();
  }

  load(): void {
    this.state.load();
  }

  retry(): void {
    this.state.load();
  }

  previousPage(): void {
    this.state.previousPage();
  }

  nextPage(): void {
    this.state.nextPage();
  }

  onSearch(event: Event): void {
    this.state.setSearchTerm((event.target as HTMLInputElement).value);
  }

  clearSearch(): void {
    this.state.setSearchTerm('');
  }

  selectQuote(id: number): void {
    this.state.selectQuote(id);
  }

  retryDetail(): void {
    this.state.retryDetail();
  }

  clearSelection(): void {
    this.state.clearSelection();
  }

  logout(): void {
    this.auth.logout();
    // The focused Logout button is about to disappear; keep keyboard focus in the same place.
    afterNextRender(() => this.loginLink()?.nativeElement.focus(), { injector: this.injector });
  }
}
