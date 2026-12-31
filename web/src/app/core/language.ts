import { signal } from '@angular/core';
import { forgetChoice, readChoice, saveChoice } from './storage';

/** Les langues proposées. Le français est la langue du code : ses textes n'ont pas de fichier de traduction. */
export type Language = 'fr' | 'en';

export const languages: readonly { code: Language; name: string }[] = [
  { code: 'fr', name: 'Français' },
  { code: 'en', name: 'English' },
];

/** Celle choisie dans ce navigateur, sinon celle du navigateur : le français s'il le demande, l'anglais sinon. */
export function chosenLanguage(stored = readChoice('language'), asked: readonly string[] = navigator.languages ?? []): Language {
  if (languages.some((l) => l.code === stored)) return stored as Language;
  // Sans indication du navigateur : le français, langue d'origine de Kiwibi.
  if (!asked.length) return 'fr';
  return asked[0].toLowerCase().startsWith('fr') ? 'fr' : 'en';
}

/**
 * Choisie avant de se connecter (pages d'entrée) : elle l'emporte sur celle du compte à la connexion suivante,
 * qui la garde alors dans le compte.
 */
export function pickBeforeSignIn(code: Language): Promise<void> {
  saveChoice('language-picked', code);
  return switchLanguage(code);
}

/** La langue choisie avant cette connexion, une seule fois ; null si aucune. */
export function takeSignInPick(): Language | null {
  const picked = readChoice('language-picked');
  forgetChoice('language-picked');
  return languages.some((l) => l.code === picked) ? (picked as Language) : null;
}

/**
 * À la connexion : la langue choisie juste avant gagne et devient celle du compte ; sinon celle du compte
 * s'impose (elle suit la personne d'un appareil à l'autre) ; sans l'une ni l'autre, celle de la page devient la sienne.
 * Rend la langue à enregistrer dans le compte, ou null.
 */
export function signInLanguage(saved: Language | null | undefined, page: Language): Language | null {
  const picked = takeSignInPick();
  if (picked) return picked === saved ? null : picked;
  if (saved) {
    void switchLanguage(saved);
    return null;
  }
  return page;
}

/**
 * La langue de la page. Elle change sans recharger : textes, dates et nombres la suivent (core/translation.ts).
 * Posée au démarrage par provideTranslation() ; le français pour les essais.
 */
export const pageLanguage = signal<Language>('fr');

/** Ce qui charge les textes d'une langue avant de l'afficher ; posé par provideTranslation(). */
let loadTexts: (code: Language) => Promise<void> = async () => undefined;
export const whenSwitching = (load: typeof loadTexts) => (loadTexts = load);

/** Garde le choix et passe la page dans cette langue, une fois ses textes chargés. */
export async function switchLanguage(code: Language): Promise<void> {
  saveChoice('language', code);
  if (code === pageLanguage()) return;
  await loadTexts(code);
  document.documentElement.lang = code;
  pageLanguage.set(code);
}
