import { HttpErrorResponse, HttpInterceptorFn } from '@angular/common/http';
import { retry, throwError, timer } from 'rxjs';

export const MAX_RETRIES = 2;
/** The delay before the first retry; it doubles for each one after that (300 ms, 600 ms). */
export const INITIAL_RETRY_DELAY_MS = 300;

/**
 * 0 is a network failure. 500 is left out because the backend returns it for unhandled exceptions,
 * which fail the same way every time.
 */
const TRANSIENT_STATUSES: readonly number[] = [0, 502, 503, 504];

/** Retries GET requests that failed for a transient reason. Writes are never repeated. */
export const retryInterceptor: HttpInterceptorFn = (req, next) => {
  if (req.method !== 'GET') {
    return next(req);
  }
  return next(req).pipe(
    retry({
      count: MAX_RETRIES,
      delay: (error: unknown, retryNumber) =>
        isTransient(error)
          ? timer(INITIAL_RETRY_DELAY_MS * 2 ** (retryNumber - 1))
          : throwError(() => error),
    }),
  );
};

function isTransient(error: unknown): boolean {
  return error instanceof HttpErrorResponse && TRANSIENT_STATUSES.includes(error.status);
}
