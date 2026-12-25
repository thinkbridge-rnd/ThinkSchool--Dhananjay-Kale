import { ChangeDetectionStrategy, Component, computed, inject } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { map } from 'rxjs';

import { QuoteDetailResult } from './quotes.resolvers';
import { quoteTransitionName } from './view-transitions';

/** The quote named by the `:id` route parameter. */
@Component({
  selector: 'app-quote-detail',
  imports: [RouterLink],
  templateUrl: './quote-detail.html',
  styleUrl: './quotes-browser.css',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class QuoteDetail {
  private readonly router = inject(Router);

  readonly result = toSignal(
    inject(ActivatedRoute).data.pipe(map((data) => data['result'] as QuoteDetailResult)),
    { requireSync: true },
  );
  readonly loading = computed(() => this.router.currentNavigation() !== null);
  readonly transitionName = quoteTransitionName;

  retry(): void {
    void this.router.navigateByUrl(this.router.url, { onSameUrlNavigation: 'reload' });
  }
}
