import { HttpClient } from '@angular/common/http';
import { Injectable, computed, inject, signal, untracked } from '@angular/core';
import { Observable, catchError, map, of, shareReplay, switchMap, tap, throwError } from 'rxjs';

import { API_BASE_URL } from '../core/config/api.config';

export const AUTH_STORAGE_KEY = 'quotes-dashboard.auth';

/**
 * Mirrors `LoginResponse` and `RefreshResponse` in the backend's AuthContracts.cs. `expires_in` is
 * not used: an expired access token is detected by the API's 401, not by a client-side clock.
 */
export interface TokenResponse {
  readonly access_token: string;
  readonly refresh_token: string;
  readonly expires_in: number;
}

interface Session {
  readonly accessToken: string;
  readonly refreshToken: string;
}

/**
 * Owns the JWT session. Tokens live in sessionStorage, so they last until the tab closes. Any
 * script running on the page can read them there: this is not a protection against XSS.
 */
@Injectable({ providedIn: 'root' })
export class AuthService {
  private readonly http = inject(HttpClient);
  private readonly authUrl = `${inject(API_BASE_URL)}/api/auth`;
  private readonly session = signal<Session | null>(readStoredSession());

  /** The refresh in progress for the current session, shared by every request that needs it. */
  private pendingRefresh?: Observable<Session>;

  /** True while there is a session. Its access token may have expired but still be refreshable. */
  readonly isAuthenticated = computed(() => this.session() !== null);

  /** Untracked, so sending a request inside an effect does not subscribe it to token changes. */
  getAccessToken(): string | null {
    return untracked(this.session)?.accessToken ?? null;
  }

  login(email: string, password: string): Observable<void> {
    return this.http.post<TokenResponse>(`${this.authUrl}/login`, { email, password }).pipe(
      map(toSession),
      tap((session) => this.setSession(session)),
      map(() => undefined),
    );
  }

  /**
   * Emits a new access token. Concurrent callers share one request, because the backend rotates the
   * refresh token on every use and treats a second use of the old one as theft.
   */
  refreshAccessToken(): Observable<string> {
    const session = untracked(this.session);
    if (!session) {
      return throwError(() => new Error('There is no session to refresh.'));
    }
    this.pendingRefresh ??= this.requestRefresh(session);
    return this.pendingRefresh.pipe(
      map((renewed) => {
        if (untracked(this.session) !== renewed) {
          throw new Error('The session ended while it was being refreshed.');
        }
        return renewed.accessToken;
      }),
    );
  }

  /** Signs out locally at once, then revokes the refresh token on the backend (best effort). */
  logout(): void {
    const session = untracked(this.session);
    const pendingRefresh = this.pendingRefresh;
    this.setSession(null);
    if (!session) {
      return;
    }
    // A refresh in progress replaces the refresh token, so wait for the one that must be revoked.
    (pendingRefresh ?? of(session))
      .pipe(
        switchMap(({ refreshToken }) => this.http.post(`${this.authUrl}/logout`, { refreshToken })),
        catchError(() => of(null)), // The user is already signed out here; nothing to recover.
      )
      .subscribe();
  }

  private requestRefresh(session: Session): Observable<Session> {
    // The user may log out, or in again, before the response arrives. That newer state wins.
    const isCurrent = () => untracked(this.session) === session;
    return this.http
      .post<TokenResponse>(`${this.authUrl}/refresh`, { refreshToken: session.refreshToken })
      .pipe(
        map(toSession),
        tap({
          next: (renewed) => isCurrent() && this.setSession(renewed),
          error: () => isCurrent() && this.setSession(null),
        }),
        // Not ref-counted: cancelling the request that triggered the refresh must not cancel the
        // refresh itself, or the rotated token would be lost.
        shareReplay({ bufferSize: 1, refCount: false }),
      );
  }

  private setSession(session: Session | null): void {
    this.pendingRefresh = undefined; // It belonged to the previous session.
    this.session.set(session);
    try {
      if (session) {
        sessionStorage.setItem(AUTH_STORAGE_KEY, JSON.stringify(session));
      } else {
        sessionStorage.removeItem(AUTH_STORAGE_KEY);
      }
    } catch {
      // Storage can be unavailable; the session then only lasts until the page reloads.
    }
  }
}

function toSession(response: TokenResponse): Session {
  const session = { accessToken: response?.access_token, refreshToken: response?.refresh_token };
  if (!isSession(session)) {
    throw new Error('The authentication response did not contain valid tokens.');
  }
  return session;
}

function readStoredSession(): Session | null {
  try {
    const stored: unknown = JSON.parse(sessionStorage.getItem(AUTH_STORAGE_KEY) ?? 'null');
    if (isSession(stored)) {
      return stored;
    }
    sessionStorage.removeItem(AUTH_STORAGE_KEY);
  } catch {
    // Unavailable storage or malformed JSON: start signed out. The next login overwrites it.
  }
  return null;
}

function isSession(value: unknown): value is Session {
  const { accessToken, refreshToken } = (value ?? {}) as Partial<Record<keyof Session, unknown>>;
  return isNonEmptyString(accessToken) && isNonEmptyString(refreshToken);
}

function isNonEmptyString(value: unknown): value is string {
  return typeof value === 'string' && value !== '';
}
