import { InjectionToken, Signal } from '@angular/core';

/** Vrai tant que quelqu'un est connecté. Chaque application (Kiwibi, l'administration) donne le sien. */
export const SIGNED_IN = new InjectionToken<Signal<boolean>>('signed-in');
