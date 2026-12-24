import { HttpErrorResponse } from '@angular/common/http';

/** Messages per invalid field. The keys keep the backend's casing, e.g. `page` or `Author`. */
export type ValidationErrors = Readonly<Record<string, readonly string[]>>;

/**
 * The `application/problem+json` members the backend sends. All are optional: a 404 has no
 * `detail`, a 500 has no `traceId`, and only validation failures have `errors`.
 */
export interface ProblemDetails {
  readonly type?: string;
  readonly title?: string;
  readonly status?: number;
  readonly detail?: string;
  readonly instance?: string;
  readonly traceId?: string;
  readonly errors?: ValidationErrors;
}

/**
 * A failed API request with its problem details and a message that can be shown to the user.
 * It is still an HttpErrorResponse, with the original body in `error`, so code that checks
 * `instanceof HttpErrorResponse`, `status` or `error.errors` works unchanged.
 */
export class ApiError extends HttpErrorResponse {
  readonly validationErrors?: ValidationErrors;
  readonly traceId?: string;
  /** Written for developers; not included in `userMessage`. */
  readonly detail?: string;
  readonly instance?: string;

  constructor(
    response: HttpErrorResponse,
    problem: ProblemDetails,
    readonly userMessage: string,
  ) {
    super({
      error: response.error,
      headers: response.headers,
      status: response.status,
      statusText: response.statusText,
      url: response.url ?? undefined,
      redirected: response.redirected,
      responseType: response.responseType,
    });
    this.validationErrors = problem.errors;
    this.traceId = problem.traceId;
    this.detail = problem.detail;
    this.instance = problem.instance;
  }
}
