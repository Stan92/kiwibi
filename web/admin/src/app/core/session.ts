import { HttpClient, HttpErrorResponse, HttpInterceptorFn } from '@angular/common/http';
import { Injectable, computed, inject, signal } from '@angular/core';
import { CanActivateFn, Router } from '@angular/router';
import { catchError, firstValueFrom, throwError } from 'rxjs';
import { signInLanguage } from '@kiwibi/core/language';
import { language } from '@kiwibi/core/locale';
import { Me, SignInStep } from './models';

/**
 * L'exploitant connecté. La session tient dans un cookie que la page ne lit pas (HttpOnly) : on sait qu'elle vaut
 * quand /api/me répond.
 */
@Injectable({ providedIn: 'root' })
export class OperatorSession {
  private readonly http = inject(HttpClient);
  private readonly router = inject(Router);

  readonly me = signal<Me | null>(null);
  readonly signedIn = computed(() => this.me() !== null);
  readonly isSuper = computed(() => this.me()?.role === 'superAdministrator');

  async restore(): Promise<void> {
    try {
      const me = await firstValueFrom(this.http.get<Me>('/api/me'));
      this.me.set(me);
      // Comme dans Kiwibi : la langue choisie juste avant de se connecter l'emporte, sinon celle du compte (signInLanguage).
      const keep = signInLanguage(me.language, language());
      if (keep) void firstValueFrom(this.http.put('/api/me/language', { language: keep })).catch(() => undefined);
    } catch {
      this.me.set(null);
    }
  }

  /** Après une étape de connexion : connecté si elle est finie. */
  async follow(step: SignInStep): Promise<SignInStep> {
    if (step.next === 'done') await this.restore();
    return step;
  }

  async logout(): Promise<void> {
    await firstValueFrom(this.http.post('/api/me/sign-out', null));
    this.expire();
  }

  /** La session est finie (déconnexion, 30 minutes sans activité…) : retour à la connexion. */
  expire(): void {
    if (!this.me()) return;
    this.me.set(null);
    void this.router.navigateByUrl('/login');
  }
}

/** Une session finie pendant que la page était ouverte ramène à la connexion. */
export const expiredInterceptor: HttpInterceptorFn = (request, next) => {
  const session = inject(OperatorSession);
  return next(request).pipe(
    catchError((error: unknown) => {
      if (error instanceof HttpErrorResponse && error.status === 401 && !request.url.startsWith('/api/auth/')) session.expire();
      return throwError(() => error);
    }),
  );
};

export const signedIn: CanActivateFn = () => inject(OperatorSession).signedIn() || inject(Router).createUrlTree(['/login']);

export const signedOut: CanActivateFn = () => !inject(OperatorSession).signedIn() || inject(Router).createUrlTree(['/']);

/** La liste des collaborateurs est cachée aux administrateurs ; le serveur la leur refuse aussi. */
export const superAdministrator: CanActivateFn = () =>
  inject(OperatorSession).isSuper() || inject(Router).createUrlTree(['/']);
