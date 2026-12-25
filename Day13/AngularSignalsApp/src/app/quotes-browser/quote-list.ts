import { ChangeDetectionStrategy, Component, computed, inject } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { map } from 'rxjs';

import { QuoteListResult } from './quotes.resolvers';
import { quoteTransitionName } from './view-transitions';

/** One page of quotes. The page number lives in the URL, so browser Back restores it. */
@Component({
  selector: 'app-quote-list',
  imports: [RouterLink],
  templateUrl: './quote-list.html',
  styleUrl: './quotes-browser.css',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class QuoteList {
  private readonly router = inject(Router);

  readonly result = toSignal(
    inject(ActivatedRoute).data.pipe(map((data) => data['result'] as QuoteListResult)),
    { requireSync: true },
  );
  readonly loading = computed(() => this.router.currentNavigation() !== null);
  readonly transitionName = quoteTransitionName;

  retry(): void {
    void this.router.navigateByUrl(this.router.url, { onSameUrlNavigation: 'reload' });
  }
}
