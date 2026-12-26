import { InjectionToken, isDevMode } from '@angular/core';

/** The temporary Azure deployment of the Quotes API. This is a public address, not a secret. */
export const PRODUCTION_API_BASE_URL =
  'https://quotes-api-day5.delightfulsea-a9d12f3f.centralindia.azurecontainerapps.io';

/** Empty in development, so URLs stay relative and `ng serve` forwards them via proxy.conf.json. */
export function apiBaseUrlFor(devMode: boolean): string {
  return devMode ? '' : PRODUCTION_API_BASE_URL;
}

/**
 * Prefix for every `/api/...` URL, without a trailing slash. `isDevMode()` is false in optimized
 * builds, which is what `ng build` produces by default.
 */
export const API_BASE_URL = new InjectionToken<string>('API_BASE_URL', {
  providedIn: 'root',
  factory: () => apiBaseUrlFor(isDevMode()),
});
