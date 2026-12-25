import { TestBed } from '@angular/core/testing';

import { API_BASE_URL, apiBaseUrlFor } from './api.config';

describe('API base URL', () => {
  it('is empty in development, so requests stay relative', () => {
    expect(apiBaseUrlFor(true)).toBe('');
    expect(TestBed.inject(API_BASE_URL)).toBe('');
  });

  it('is the Azure API origin in production, without a path or trailing slash', () => {
    const url = apiBaseUrlFor(false);
    expect(url).toBe(
      'https://quotes-api-day5.delightfulsea-a9d12f3f.centralindia.azurecontainerapps.io',
    );
    expect(new URL(url).origin).toBe(url);
  });
});
