import { DestroyRef, Signal, effect, inject, signal, untracked } from '@angular/core';
import { pageLanguage } from './language';
import { Live } from './live';

/** Relit une page à chaque changement annoncé (et de langue), mais au plus une fois par « interval » (en ms) : certaines lectures sont lourdes. */
export function refreshOnChange(reload: () => void, interval = 3000): void {
  const live = inject(Live);
  let later: ReturnType<typeof setTimeout> | undefined;
  effect(() => {
    if (live.changes() > 0)
      later ??= setTimeout(() => {
        later = undefined;
        reload();
      }, interval);
  });
  // Une autre langue : certaines données arrivent du serveur déjà traduites (Accept-Language), relues aussitôt.
  let shown = untracked(pageLanguage);
  effect(() => {
    const language = pageLanguage();
    if (language === shown) return;
    shown = language;
    untracked(reload);
  });
  inject(DestroyRef).onDestroy(() => clearTimeout(later));
}

/**
 * Relit une ressource, même si une lecture est déjà en route : celle-ci peut être partie avant le changement, et
 * « reload » l'ignorerait. La relecture est alors faite dès que la lecture en cours se termine.
 */
export function reloader(resource: { reload(): boolean; isLoading: Signal<boolean> }): () => void {
  const missed = signal(false);
  effect(() => {
    if (!missed() || resource.isLoading()) return;
    untracked(() => {
      missed.set(false);
      resource.reload();
    });
  });
  return () => {
    if (!resource.reload() && untracked(resource.isLoading)) missed.set(true);
  };
}
