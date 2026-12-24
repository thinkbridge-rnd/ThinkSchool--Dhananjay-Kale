import { DOCUMENT, inject } from '@angular/core';
import { ViewTransitionInfo } from '@angular/router';

/** Shows the new page at once, without animating, for users who prefer reduced motion. */
export function skipForReducedMotion({ transition }: Pick<ViewTransitionInfo, 'transition'>): void {
  const window = inject(DOCUMENT).defaultView;
  if (window?.matchMedia('(prefers-reduced-motion: reduce)').matches) {
    transition.skipTransition();
  }
}

/** Shared by a quote's card and its detail page, so the browser morphs one into the other. */
export function quoteTransitionName(id: number): string {
  return `quote-${id}`;
}
