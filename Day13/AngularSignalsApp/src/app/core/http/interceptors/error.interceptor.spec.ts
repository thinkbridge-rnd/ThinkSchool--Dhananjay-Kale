import {
  HttpClient,
  HttpInterceptorFn,
  provideHttpClient,
  withInterceptors,
} from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { throwError } from 'rxjs';

import { ApiError } from '../models/api-error.model';
import { errorInterceptor } from './error.interceptor';

describe('errorInterceptor', () => {
  function setUp(...inner: HttpInterceptorFn[]) {
    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(withInterceptors([errorInterceptor, ...inner])),
        provideHttpClientTesting(),
      ],
    });
    const outcome: { value?: unknown; error?: unknown } = {};
    TestBed.inject(HttpClient)
      .get('/api/quotes')
      .subscribe({
        next: (value) => (outcome.value = value),
        error: (error: unknown) => (outcome.error = error),
      });
    return { outcome, http: TestBed.inject(HttpTestingController) };
  }

  it('passes successful responses through', () => {
    const { outcome, http } = setUp();
    http.expectOne('/api/quotes').flush({ items: [] });
    expect(outcome).toEqual({ value: { items: [] } });
  });

  it('maps an error response to an ApiError', () => {
    const { outcome, http } = setUp();
    http
      .expectOne('/api/quotes')
      .flush(
        { errors: { page: ['Page must be greater than zero.'] }, traceId: 'trace-1' },
        { status: 400, statusText: 'Bad Request' },
      );
    expect(outcome.error).toBeInstanceOf(ApiError);
    expect(outcome.error).toMatchObject({
      status: 400,
      traceId: 'trace-1',
      validationErrors: { page: ['Page must be greater than zero.'] },
      userMessage: 'Page must be greater than zero.',
    });
  });

  it('maps a network failure to an ApiError', () => {
    const { outcome, http } = setUp();
    http.expectOne('/api/quotes').error(new ProgressEvent('error'));
    expect(outcome.error).toBeInstanceOf(ApiError);
    expect((outcome.error as ApiError).status).toBe(0);
  });

  it('leaves errors that are not HTTP responses alone', () => {
    const bug = new Error('bug');
    const { outcome } = setUp(() => throwError(() => bug));
    expect(outcome.error).toBe(bug);
  });
});
