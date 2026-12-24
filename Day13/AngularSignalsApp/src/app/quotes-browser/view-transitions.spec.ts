import { DOCUMENT } from '@angular/core';
import { TestBed } from '@angular/core/testing';

import { skipForReducedMotion } from './view-transitions';

describe('skipForReducedMotion', () => {
  it.each([
    [true, 1],
    [false, 0],
  ])('when the user prefers reduced motion: %s, skips %i times', (matches, calls) => {
    const matchMedia = vi.fn().mockReturnValue({ matches });
    TestBed.configureTestingModule({
      providers: [{ provide: DOCUMENT, useValue: { defaultView: { matchMedia } } }],
    });
    const skipTransition = vi.fn();
    const transition = { skipTransition } as unknown as ViewTransition;

    TestBed.runInInjectionContext(() => skipForReducedMotion({ transition }));

    expect(matchMedia).toHaveBeenCalledWith('(prefers-reduced-motion: reduce)');
    expect(skipTransition).toHaveBeenCalledTimes(calls);
  });
});
