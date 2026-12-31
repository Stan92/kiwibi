import { provideHttpClient, withInterceptors } from '@angular/common/http';
import {
  ApplicationConfig,
  inject,
  isDevMode,
  provideAppInitializer,
  provideBrowserGlobalErrorListeners,
} from '@angular/core';
import { provideRouter, withComponentInputBinding } from '@angular/router';
import { provideServiceWorker } from '@angular/service-worker';
import { routes } from './app.routes';
import { authInterceptor } from './core/auth.interceptor';
import { languageInterceptor } from './core/language.interceptor';
import { Install } from './core/install';
import { Push } from './core/push';
import { Session } from './core/session';
import { Updates } from './core/updates';
import { provideTranslation } from './core/translation';
import { providePageTitle } from './core/page-title';
import { SIGNED_IN } from './shared/signed-in';

export const appConfig: ApplicationConfig = {
  providers: [
    provideBrowserGlobalErrorListeners(),
    provideRouter(routes, withComponentInputBinding()),
    { provide: SIGNED_IN, useFactory: () => inject(Session).signedIn },
    provideHttpClient(withInterceptors([languageInterceptor, authInterceptor])),
    // Les textes de la langue choisie, chargés avant la première page.
    provideTranslation(),
    providePageTitle(),
    // La première page attend de savoir si quelqu'un est connecté.
    provideAppInitializer(() => inject(Session).restore()),
    // Le programme de fond : il garde l'application pour l'ouvrir sans attendre, et affiche les notifications.
    // Absent pendant le développement, où il servirait d'anciennes pages.
    provideServiceWorker('ngsw-worker.js', { enabled: !isDevMode(), registrationStrategy: 'registerWhenStable:30000' }),
    provideAppInitializer(() => inject(Updates).watch()),
    provideAppInitializer(() => inject(Install).listen()),
    // Dès le démarrage : un appareil abonné le redit au serveur à chaque connexion.
    provideAppInitializer(() => void inject(Push)),
  ],
};
