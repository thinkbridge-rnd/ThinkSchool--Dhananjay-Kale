import { HttpErrorResponse } from '@angular/common/http';

import { ApiError, ProblemDetails, ValidationErrors } from '../models/api-error.model';

export function toApiError(response: HttpErrorResponse): ApiError {
  const problem = readProblemDetails(response.error);
  return new ApiError(response, problem, describe(response, problem));
}

/**
 * Keeps only the members that are present with the expected type. The body can be anything: null,
 * a proxy's HTML page, or a ProgressEvent or TypeError when no response arrived.
 */
export function readProblemDetails(body: unknown): ProblemDetails {
  if (!isRecord(body)) {
    return {};
  }
  return {
    type: stringOrUndefined(body['type']),
    title: stringOrUndefined(body['title']),
    status: typeof body['status'] === 'number' ? body['status'] : undefined,
    detail: stringOrUndefined(body['detail']),
    instance: stringOrUndefined(body['instance']),
    traceId: stringOrUndefined(body['traceId']),
    errors: readValidationErrors(body['errors']),
  };
}

function readValidationErrors(value: unknown): ValidationErrors | undefined {
  if (!isRecord(value)) {
    return undefined;
  }
  const entries = Object.entries(value)
    .map(([field, messages]) => [field, Array.isArray(messages) ? messages.filter(isText) : []])
    .filter(([, messages]) => messages.length > 0);
  return entries.length > 0 ? Object.fromEntries(entries) : undefined;
}

function describe(response: HttpErrorResponse, problem: ProblemDetails): string {
  const { status, statusText } = response;
  const returned = `The Quotes API returned ${status}${statusText ? ` ${statusText}` : ''}.`;

  if (status === 0) {
    return 'Could not reach the Quotes API. Make sure it is running on http://localhost:5029.';
  }
  if (status < 400) {
    return 'The Quotes API sent a response that could not be read.';
  }
  if (status === 500) {
    return `${returned} The server hit an internal error while handling the request.`;
  }
  if (status > 500) {
    return `${returned} The server is temporarily unable to handle the request.`;
  }
  if (problem.errors) {
    return Object.values(problem.errors).flat().join(' ');
  }
  switch (status) {
    case 400:
      return 'The Quotes API did not accept the request.';
    case 401:
      return 'You need to sign in to do that.';
    case 403:
      return 'Your account is not allowed to do that.';
    case 404:
      return 'The requested item was not found.';
    default:
      return returned;
  }
}

function isRecord(value: unknown): value is Record<string, unknown> {
  return typeof value === 'object' && value !== null;
}

function isText(value: unknown): value is string {
  return typeof value === 'string' && value !== '';
}

function stringOrUndefined(value: unknown): string | undefined {
  return isText(value) ? value : undefined;
}
