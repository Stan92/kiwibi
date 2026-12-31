import { HttpErrorResponse } from '@angular/common/http';
import { t } from './translation';

/** Une erreur constatée dans la page, dont le message est à montrer tel quel. */
export class PageError extends Error {}

/** Une réponse attendue en fichier ou en texte arrive ainsi même quand c'est un refus : l'explication du serveur y est relue. */
export async function fileError(error: unknown): Promise<unknown> {
  if (!(error instanceof HttpErrorResponse)) return error;
  const body: unknown = error.error;
  if (!(body instanceof Blob) && typeof body !== 'string') return error;
  try {
    const detail: unknown = JSON.parse(typeof body === 'string' ? body : await body.text()).detail;
    return typeof detail === 'string' ? new PageError(detail) : error;
  } catch {
    return error;
  }
}

/** Un message à montrer tel quel. Le serveur explique ses refus en français, dans « detail ». */
export function errorMessage(error: unknown): string {
  if (error instanceof HttpErrorResponse) {
    if ([0, 502, 504].includes(error.status)) return t('Le serveur ne répond pas. Réessayez dans un instant.');
    if (typeof error.error?.detail === 'string') return error.error.detail;
  }
  // Un refus de la page elle-même, écrit pour être lu.
  if (error instanceof PageError) return error.message;
  return t('Une erreur est survenue. Réessayez dans un instant.');
}
