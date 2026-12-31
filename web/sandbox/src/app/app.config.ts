import { provideHttpClient, withInterceptors } from '@angular/common/http';
import { ApplicationConfig, provideBrowserGlobalErrorListeners } from '@angular/core';
import { provideRouter } from '@angular/router';
import { languageInterceptor } from '@kiwibi/core/language.interceptor';
import { providePageTitle } from '@kiwibi/core/page-title';
import { provideTranslation } from '@kiwibi/core/translation';
import { routes } from './app.routes';

// Ni compte ni session : le visiteur est reconnu par le cookie de son espace (SIGNED_IN n'est pas fourni).
export const appConfig: ApplicationConfig = {
  providers: [
    provideBrowserGlobalErrorListeners(),
    provideRouter(routes),
    provideHttpClient(withInterceptors([languageInterceptor])),
    provideTranslation(),
    providePageTitle(),
  ],
};

