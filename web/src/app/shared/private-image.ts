import { httpResource } from '@angular/common/http';
import { Signal, effect, signal } from '@angular/core';

export interface PrivateImage {
  /** De quoi l'afficher, ou null tant qu'elle n'est pas là. */
  source: Signal<string | null>;
  failed: () => boolean;
}

/** Une image que le serveur ne donne qu'avec le jeton de la session, ce que ne ferait pas une simple adresse. */
export function privateImage(address: () => string | undefined): PrivateImage {
  const image = httpResource.blob(address);
  const source = signal<string | null>(null);
  effect((onCleanup) => {
    if (!image.hasValue()) return;
    const url = URL.createObjectURL(image.value());
    source.set(url);
    onCleanup(() => {
      source.set(null);
      URL.revokeObjectURL(url);
    });
  });
  return { source, failed: () => !!image.error() };
}
