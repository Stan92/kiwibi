import { HttpClient } from '@angular/common/http';
import { inject, provideAppInitializer } from '@angular/core';
import {
  InterpolationParameters, MissingTranslationHandler, TranslateDefaultParser, MissingTranslationHandlerParams, TranslateLoader, TranslateParser,
  TranslateService, TranslationObject, provideMissingTranslationHandler, provideTranslateLoader, provideTranslateService,
} from '@ngx-translate/core';
import { Observable, firstValueFrom } from 'rxjs';
import { chosenLanguage, pageLanguage, whenSwitching } from './language';

/*
 * Les textes, par ngx-translate : la langue change sans recharger la page.
 * La clé d'un texte est le texte français lui-même, paramètres compris : « Voir les {{count}} appareils ».
 * - modèle : « 'Mon compte' | translate » dans une interpolation ou une liaison, avec ses paramètres : « … | translate: { n } » ;
 * - code : « t('Texte') », avec ses paramètres en second ; lu dans un computed (ou une fonction appelée par un modèle), il suit la langue ;
 * - texte gardé pour plus tard (constante, liste) : mark('Texte'), traduit au moment de l'afficher.
 * Une clé est toujours écrite en entier, jamais composée, et suivie aussitôt de « | translate » (pas de « a ? 'x' : 'y' | translate » :
 * « a ? ('x' | translate) : ('y' | translate) ») : `npm run i18n` la retrouve dans le code et vérifie sa traduction.
 * Un même texte qui se traduit autrement prend un identifiant « @nom », écrit aussi en français (src/i18n/fr).
 */

/** Une clé, pour la traduire plus tard : ne fait rien, mais `npm run i18n` la voit. */
export const mark = <T extends string>(text: T): T => text;

class JsonLoader implements TranslateLoader {
  private readonly http = inject(HttpClient);
  getTranslation(lang: string): Observable<TranslationObject> {
    return this.http.get<TranslationObject>(`i18n/${lang}.json`);
  }
}

/** En français, un guillemet ou un « ? » ne passe jamais seul à la ligne : son espace devient insécable. */
export const unbroken = (text: string): string => text.replace(/« /g, '«\u00a0').replace(/ (?=[»:;?!](?:\W|$))/g, '\u00a0');

/** Sans traduction (le français) : la clé elle-même, avec ses paramètres. */
class KeyAsText implements MissingTranslationHandler {
  private readonly parser = inject(TranslateParser);
  handle({ key, interpolateParams }: MissingTranslationHandlerParams): string {
    return this.parser.interpolate(key, interpolateParams as InterpolationParameters) ?? key;
  }
}

/** Le même à l'écran, avec ses espaces insécables ; les essais Vitest comparent des textes simples. */
class KeyOnScreen extends KeyAsText {
  override handle(params: MissingTranslationHandlerParams): string {
    return super.handle({ ...params, key: unbroken(params.key) });
  }
}

/** Le service de la page, posé au démarrage : t() le lit hors de tout composant. */
let service: TranslateService | undefined;

/** Pour app.config.ts : la page attend les textes de sa langue avant de s'afficher. */
export function provideTranslation() {
  return [
    provideTranslateService({ loader: provideTranslateLoader(JsonLoader), missingTranslationHandler: provideMissingTranslationHandler(KeyOnScreen) }),
    provideAppInitializer(() => {
      service = inject(TranslateService);
      const translate = service;
      whenSwitching(async (code) => void (await firstValueFrom(translate.use(code))));
      pageLanguage.set(chosenLanguage());
      document.documentElement.lang = pageLanguage();
      return firstValueFrom(translate.use(pageLanguage()));
    }),
  ];
}

/** Pour les essais Vitest : les textes en français, sans fichier. */
export function provideTestTranslation() {
  return [
    provideTranslateService({ lang: 'fr', missingTranslationHandler: provideMissingTranslationHandler(KeyAsText) }),
    provideAppInitializer(() => {
      service = inject(TranslateService);
      return firstValueFrom(service.use('fr'));
    }),
  ];
}

/** Un texte dans la langue de la page. Lu dans un computed, il suit la langue. */
export function t(key: string, params?: InterpolationParameters): string {
  pageLanguage();
  if (!service) return new TranslateDefaultParser().interpolate(key, params) ?? key;
  service.currentLang();
  return service.instant(key, params) as string;
}
