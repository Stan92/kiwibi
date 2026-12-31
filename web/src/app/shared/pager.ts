import { Component, computed, input, output } from '@angular/core';
import { t } from '../core/translation';

/** Les numéros à montrer : la première page, la dernière, celles autour de la page lue. Null : des pages sautées. */
export function pageNumbers(current: number, count: number): (number | null)[] {
  // Sept cases au plus, pour tenir sur un téléphone, et toujours autant : les boutons ne bougent pas sous le doigt.
  if (count <= 7) return Array.from({ length: count }, (_, i) => i + 1);
  if (current <= 4) return [1, 2, 3, 4, 5, null, count];
  if (current >= count - 3) return [1, null, count - 4, count - 3, count - 2, count - 1, count];
  return [1, null, current - 1, current, current + 1, null, count];
}

/** Le bas d'une liste : ce qui est affiché, et les pages. */
@Component({
  selector: 'kiwibi-pager',
  template: `
    <div class="kb-pager">
      <span class="text-secondary" role="status">{{ range() }}</span>
      @if (count() > 1) {
        <nav [attr.aria-label]="pagesLabel()">
          <ul class="pagination">
            @for (page of numbers(); track $index) {
              @if (page === null) {
                <li class="page-item disabled" aria-hidden="true"><span class="page-link">…</span></li>
              } @else {
                <li class="page-item" [class.active]="page === current()">
                  <button
                    type="button" class="page-link" [attr.aria-label]="pageLabel(page)"
                    [attr.aria-current]="page === current() ? 'page' : null" (click)="choose.emit(page)"
                  >{{ page }}</button>
                </li>
              }
            }
          </ul>
        </nav>
      }
    </div>
  `,
})
export class Pager {
  /** Ce qui est listé, au pluriel : « appareils ». */
  readonly label = input.required<string>();
  readonly current = input.required<number>();
  readonly total = input.required<number>();
  readonly size = input.required<number>();
  readonly choose = output<number>();

  protected readonly count = computed(() => Math.ceil(this.total() / this.size()));
  protected readonly numbers = computed(() => pageNumbers(this.current(), this.count()));
  protected readonly range = computed(() => {
    const total = this.total();
    if (this.count() <= 1) return total === 0 ? t('Aucun résultat') : total === 1 ? t('1 résultat') : t('{{total}} résultats', { total });
    const first = (this.current() - 1) * this.size() + 1;
    const last = Math.min(first + this.size() - 1, total);
    return t('{{first}} à {{last}} sur {{total}}', { first, last, total });
  });
  protected readonly pagesLabel = computed(() => t('Pages : {{list}}', { list: this.label() }));

  protected pageLabel(page: number): string {
    return t('Page {{page}}', { page });
  }
}
