import { HttpResourceRef } from '@angular/common/http';
import { Signal, linkedSignal } from '@angular/core';

/**
 * La dernière réponse reçue : elle reste affichée pendant une nouvelle lecture ou une panne. Null tant que rien
 * n'est arrivé, et de nouveau si « owner » change : un autre utilisateur ne voit pas les données du précédent.
 */
export function latest<T>(resource: HttpResourceRef<T | undefined>, owner: () => unknown = () => null): Signal<T | null> {
  return linkedSignal<{ owner: unknown; value: T | undefined }, T | null>({
    source: () => ({ owner: owner(), value: resource.hasValue() ? resource.value() : undefined }),
    computation: (now, before) =>
      now.value ?? (before && before.source.owner === now.owner ? before.value : null),
  }).asReadonly();
}
