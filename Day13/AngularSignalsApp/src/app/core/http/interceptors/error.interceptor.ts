import { HttpErrorResponse, HttpInterceptorFn } from '@angular/common/http';
import { catchError, throwError } from 'rxjs';

import { toApiError } from '../mappers/problem-details.mapper';

/**
 * Turns every failed response into an ApiError. Register it first: errors reach interceptors in
 * reverse order, so authInterceptor handles the original 401 before it is mapped here.
 */
export const errorInterceptor: HttpInterceptorFn = (req, next) =>
  next(req).pipe(
    catchError((error: unknown) =>
      throwError(() => (error instanceof HttpErrorResponse ? toApiError(error) : error)),
    ),
  );
