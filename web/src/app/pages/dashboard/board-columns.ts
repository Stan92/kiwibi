import { DestroyRef, ElementRef, Signal, inject, signal } from '@angular/core';
import { Cell } from '../../core/home-grid';
import { HomeWidget } from '../../core/home-layout';

export interface BoardWidth {
  columns: 2 | 4;
  /** Un téléphone : une pièce, une courbe ou une photo y prend toute la largeur. */
  narrow: boolean;
}

const widthOf = (points: number): BoardWidth => ({ columns: points < 720 ? 2 : 4, narrow: points < 560 });

/** La place que la page laisse à la grille : le menu, ouvert ou réduit, en prend une part. À appeler dans un composant. */
export function boardWidth(): Signal<BoardWidth> {
  const host = inject<ElementRef<HTMLElement>>(ElementRef).nativeElement;
  const width = signal(widthOf(innerWidth), { equal: (a, b) => a.columns === b.columns && a.narrow === b.narrow });
  const observer = new ResizeObserver(([entry]) => width.set(widthOf(entry.contentRect.width)));
  observer.observe(host);
  inject(DestroyRef).onDestroy(() => observer.disconnect());
  return width;
}

const wide = ['room', 'chart', 'photo'];
const elastic = [...wide, 'map', 'today'];

/** Ce qu'un widget demande à la grille. « rows » : sa hauteur, en rangées. */
export const cellOf = (item: HomeWidget, rows: number, { columns, narrow }: BoardWidth): Cell<HomeWidget> => ({
  item, rows, elastic: elastic.includes(item.kind), columns: columns === 4 ? item.size : item.size > 1 || (narrow && wide.includes(item.kind)) ? 2 : 1,
});
