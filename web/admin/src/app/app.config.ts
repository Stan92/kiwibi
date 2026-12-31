import { provideHttpClient, withInterceptors } from '@angular/common/http';
import { ApplicationConfig, inject, provideAppInitializer, provideBrowserGlobalErrorListeners } from '@angular/core';
import { provideRouter, withComponentInputBinding } from '@angular/router';
import { languageInterceptor } from '@kiwibi/core/language.interceptor';
import { SIGNED_IN } from '@kiwibi/shared/signed-in';
import { provideTranslation } from '@kiwibi/core/translation';
import { providePageTitle } from '@kiwibi/core/page-title';
import { routes } from './app.routes';
import { backgroundInterceptor } from './core/live';
import { OperatorSession, expiredInterceptor } from './core/session';

export const appConfig: ApplicationConfig = {
  providers: [
    provideBrowserGlobalErrorListeners(),
    provideRouter(routes, withComponentInputBinding()),
    provideHttpClient(withInterceptors([languageInterceptor, expiredInterceptor, backgroundInterceptor])),
    // Les textes de la langue choisie, chargés avant la première page.
    provideTranslation(),
    providePageTitle(),
    { provide: SIGNED_IN, useFactory: () => inject(OperatorSession).signedIn },
    // La première page attend de savoir si quelqu'un est connecté.
    provideAppInitializer(() => inject(OperatorSession).restore()),
  ],
};
