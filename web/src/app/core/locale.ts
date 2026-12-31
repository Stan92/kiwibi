import { computed } from '@angular/core';
import { pageLanguage } from './language';

/** La langue de la page, qui change sans recharger. À lire dans un computed ou un modèle pour la suivre. */
export const language = pageLanguage.asReadonly();

/** Pour les dates et les nombres. */
export const locale = computed(() => (language() === 'en' ? 'en-US' : 'fr-FR'));

/**
 * Un format de date gardé par langue : « const day = dateFormat({ … }) », puis « day().format(date) ».
 * Lu dans un computed ou un modèle, il suit la langue.
 */
export function dateFormat(options: Intl.DateTimeFormatOptions): () => Intl.DateTimeFormat {
  const formats = new Map<string, Intl.DateTimeFormat>();
  return () => {
    const code = locale();
    let format = formats.get(code);
    if (!format) formats.set(code, (format = new Intl.DateTimeFormat(code, options)));
    return format;
  };
}
