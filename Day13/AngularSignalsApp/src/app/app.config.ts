import {
  ApplicationConfig,
  provideBrowserGlobalErrorListeners,
  provideZonelessChangeDetection,
} from '@angular/core';
import {
  HttpInterceptorFn,
  provideHttpClient,
  withFetch,
  withInterceptors,
} from '@angular/common/http';
import { provideRouter } from '@angular/router';

import { routes } from './app.routes';
import { authInterceptor } from './auth/auth.interceptor';
import { errorInterceptor } from './core/http/interceptors/error.interceptor';
import { retryInterceptor } from './core/http/interceptors/retry.interceptor';

/**
 * Requests pass through in this order and errors come back in reverse. Transient failures are
 * therefore retried first, then authInterceptor sees the original 401 and can refresh the token,
 * and only errors that remain after that are mapped to an ApiError.
 */
export const httpInterceptors: HttpInterceptorFn[] = [
  errorInterceptor,
  authInterceptor,
  retryInterceptor,
];

export const appConfig: ApplicationConfig = {
  providers: [
    provideBrowserGlobalErrorListeners(),
    // Signal-driven change detection; zone.js is not installed or loaded.
    provideZonelessChangeDetection(),
    provideHttpClient(withFetch(), withInterceptors(httpInterceptors)),
    provideRouter(routes),
  ],
};
