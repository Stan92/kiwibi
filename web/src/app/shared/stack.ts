import { DestroyRef, Directive, ElementRef, afterRenderEffect, inject, input } from '@angular/core';

/** La colonne de chaque carte : à chaque fois, la moins remplie. */
export function fillColumns(heights: number[], count: number): number[] {
  const filled = Array<number>(count).fill(0);
  return heights.map((height) => {
    const column = filled.indexOf(Math.min(...filled));
    filled[column] += height;
    return column;
  });
}

/**
 * Empile des cartes de hauteurs différentes sans laisser de vide entre elles. La grille a des rangées d'un pixel,
 * et chaque carte en prend autant que sa hauteur. Une carte qui s'ouvre pousse celles du dessous sans changer personne
 * de colonne : les colonnes ne sont refaites que si leur nombre ou les cartes changent.
 */
@Directive({ selector: '[kiwibiStack]', host: { class: 'kb-stack' } })
export class Stack {
  /** Ce que montrent les cartes : elles sont relues quand il change. */
  readonly items = input.required<unknown>({ alias: 'kiwibiStack' });

  private readonly grid = inject<ElementRef<HTMLElement>>(ElementRef).nativeElement;
  private readonly observer = new ResizeObserver(() => this.arrange());
  private cards: HTMLElement[] = [];
  private columns = 0;

  constructor() {
    afterRenderEffect(() => {
      this.items();
      const cards = Array.from(this.grid.children) as HTMLElement[];
      if (cards.length === this.cards.length && cards.every((card, i) => card === this.cards[i])) return;
      this.cards = cards;
      this.columns = 0;
      this.observer.disconnect();
      [this.grid, ...cards].forEach((element) => this.observer.observe(element));
    });
    inject(DestroyRef).onDestroy(() => this.observer.disconnect());
  }

  private arrange(): void {
    const style = getComputedStyle(this.grid);
    const gap = parseFloat(style.columnGap) || 0;
    const heights = this.cards.map((card) => Math.ceil(card.getBoundingClientRect().height + gap));
    const count = style.gridTemplateColumns.split(' ').length;
    if (count !== this.columns) {
      this.columns = count;
      fillColumns(heights, count).forEach((column, i) => (this.cards[i].style.gridColumn = `${column + 1}`));
    }
    heights.forEach((height, i) => (this.cards[i].style.gridRowEnd = `span ${height}`));
  }
}
