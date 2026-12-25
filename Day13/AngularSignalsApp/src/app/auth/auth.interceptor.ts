import { HttpErrorResponse, HttpInterceptorFn, HttpRequest } from '@angular/common/http';
import { DOCUMENT, inject } from '@angular/core';
import { catchError, of, switchMap, throwError } from 'rxjs';

import { API_BASE_URL } from '../core/config/api.config';
import { AuthService } from './auth.service';

/**
 * Adds the access token to requests for the configured API. When one is rejected with a 401,
 * refreshes the token and retries that request once. If the refresh fails, the caller gets the original 401.
 */
export const authInterceptor: HttpInterceptorFn = (req, next) => {
  const auth = inject(AuthService);
  const accessToken = auth.getAccessToken();

  if (!accessToken || !needsAccessToken(req.url, inject(API_BASE_URL), inject(DOCUMENT).baseURI)) {
    return next(req);
  }

  return next(withToken(req, accessToken)).pipe(
    catchError((error: unknown) => {
      if (!(error instanceof HttpErrorResponse) || error.status !== 401) {
        return throwError(() => error);
      }
      // Another request may have refreshed the token while this one was in flight.
      const currentToken = auth.getAccessToken();
      const newToken$ =
        currentToken && currentToken !== accessToken ? of(currentToken) : auth.refreshAccessToken();

      return newToken$.pipe(
        catchError(() => throwError(() => error)),
        // Outside the outer catchError, so a second 401 goes to the caller instead of looping.
        switchMap((token) => next(withToken(req, token))),
      );
    }),
  );
};

/**
 * True for /api URLs on the API's origin, except the anonymous login, refresh and logout endpoints.
 * An empty `apiBaseUrl` resolves to the page's own origin.
 */
function needsAccessToken(url: string, apiBaseUrl: string, baseUri: string): boolean {
  const { origin, pathname } = new URL(url, baseUri);
  return (
    origin === new URL(apiBaseUrl, baseUri).origin &&
    pathname.startsWith('/api/') &&
    !pathname.startsWith('/api/auth/')
  );
}

function withToken(req: HttpRequest<unknown>, token: string): HttpRequest<unknown> {
  return req.clone({ setHeaders: { Authorization: `Bearer ${token}` } });
}
