import { HttpErrorResponse, HttpHandlerFn, HttpInterceptorFn, HttpRequest } from '@angular/common/http';
import { inject } from '@angular/core';
import { catchError, from, switchMap, throwError } from 'rxjs';
import { Session } from './session';

/** Ajoute le jeton aux demandes faites à l'API. Refusé, il est renouvelé une fois avant d'abandonner. */
export const authInterceptor: HttpInterceptorFn = (request, next) => {
  if (!request.url.startsWith('/api/') || request.url.startsWith('/api/auth/')) return next(request);
  const session = inject(Session);

  return from(session.token()).pipe(
    switchMap((token) => next(withToken(request, token))),
    catchError((error: unknown) => {
      if (!(error instanceof HttpErrorResponse) || error.status !== 401) return throwError(() => error);
      return from(session.renew()).pipe(
        switchMap((token) => {
          if (token) return retry(request, token, next);
          void session.expire();
          return throwError(() => error);
        }),
      );
    }),
  );
};

const retry = (request: HttpRequest<unknown>, token: string, next: HttpHandlerFn) =>
  next(withToken(request, token));

const withToken = (request: HttpRequest<unknown>, token: string | null) =>
  token ? request.clone({ setHeaders: { Authorization: `Bearer ${token}` } }) : request;
