import { signal } from '@angular/core';

/** Repère, dans une liste, ce qui y est entré depuis « mark » : de quoi le montrer à qui vient de le créer. */
export function freshIn(ids: () => readonly string[]) {
  const before = signal<ReadonlySet<string> | null>(null);
  const is = (id: string): boolean => !!before() && !before()!.has(id);
  return {
    mark: () => before.set(new Set(ids())),
    is,
    /** Les nouveaux d'abord : jamais sur une page qu'il faudrait chercher. */
    first: <T>(all: readonly T[], id: (one: T) => string): T[] => [...all].sort((a, b) => Number(is(id(b))) - Number(is(id(a)))),
  };
}
