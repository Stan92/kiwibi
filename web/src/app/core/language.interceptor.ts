import { HttpInterceptorFn } from '@angular/common/http';
import { pageLanguage } from './language';

/** Le serveur répond dans la langue de la page : messages d'erreur, noms qu'il fournit. */
export const languageInterceptor: HttpInterceptorFn = (request, next) =>
  request.url.startsWith('/api/') ? next(request.clone({ setHeaders: { 'Accept-Language': pageLanguage() } })) : next(request);
