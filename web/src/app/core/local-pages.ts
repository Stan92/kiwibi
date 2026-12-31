import { Signal, computed, signal } from '@angular/core';

/** Une liste déjà reçue en entier, montrée par pages de dix, comme celles que le serveur découpe. */
export interface LocalPages<T> {
  readonly size: number;
  /** La page lue : la dernière si la liste a raccourci. */
  readonly page: Signal<number>;
  readonly rows: Signal<T[]>;
  readonly total: Signal<number>;
  choose(page: number): void;
}

export function localPages<T>(all: () => T[], size = 10): LocalPages<T> {
  const wanted = signal(1);
  const total = computed(() => all().length);
  const page = computed(() => Math.min(wanted(), Math.max(1, Math.ceil(total() / size))));
  const rows = computed(() => all().slice((page() - 1) * size, page() * size));
  return { size, page, rows, total, choose: (n) => wanted.set(n) };
}
