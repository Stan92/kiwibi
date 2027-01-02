import { Component, DestroyRef, ElementRef, Injector, afterNextRender, computed, inject, signal } from '@angular/core';
import { TranslatePipe } from '@ngx-translate/core';
import { arrange } from '../../core/home-grid';
import { HomeWidget, keyOfWidget, maxWidgets, natureOf, sizesOf } from '../../core/home-layout';
import { t } from '../../core/translation';
import { Dialogs } from '../../shared/dialogs';
import { MenuAction, MoreMenu } from '../../shared/more-menu';
import { SceneActions } from '../scenes/scene-actions';
import { sizeNames } from '../walls/widget-sizes';
import { BoardLegend } from './board-legend';
import { boardWidth, cellOf } from './board-columns';
import { HomeBoard } from './home-board';
import { rowsOf } from './home-grid';

/** De combien il faut bouger après un échange avant le suivant : sinon, deux widgets s'échangeraient sans fin sous le doigt. */
const step = 22;
/** Près du haut ou du bas de l'écran, la page défile. */
const edge = 70;

/**
 * « Personnaliser » : les mêmes places que sur l'accueil, avec des widgets réduits à leur nom. Chacun se déplace par sa
 * poignée, à la souris, au doigt ou aux touches fléchées ; les pointillés montrent où il ira, les autres se rangent aussitôt.
 */
@Component({
  selector: 'kiwibi-home-editor',
  imports: [BoardLegend, MoreMenu, TranslatePipe],
  template: `
    <div>
      <button type="button" class="btn btn-plain" (click)="choose()"><i class="bi bi-ui-checks-grid me-2" aria-hidden="true"></i>{{ 'Choisir les widgets' | translate }}</button>
    </div>
    <p class="text-secondary mb-0" id="board-hint">{{ "Faites glisser un widget par sa poignée. Ce choix n'est que pour vous." | translate }}</p>
    <div class="kb-board-locked">
      <i class="bi bi-shield-check" aria-hidden="true"></i>
      <span><strong>{{ 'À regarder' | translate }}</strong><small>{{ 'Toujours en haut, pour ne jamais manquer une alerte' | translate }}</small></span>
    </div>
    @if (tiles().length) {
      <ul
        class="kb-board editing" [class.narrow]="width().columns === 2" [class.moving]="held()"
        (pointermove)="follow($event)" (pointerup)="drop()" (pointercancel)="drop()"
      >
        @for (tile of tiles(); track tile.key) {
          <li class="card kb-tile {{ tile.nature }}" [class.held]="held() === tile.key" [style.grid-area]="tile.area" [attr.data-key]="tile.key" [attr.aria-label]="tile.shown.name">
            <div class="tools">
              <button
                type="button" class="kb-grip" [attr.aria-label]="tile.move" aria-describedby="board-hint"
                (pointerdown)="take($event, tile.key)" (keydown)="press($event, tile.key)"
              ><i class="bi bi-grip-vertical" aria-hidden="true"></i></button>
              <kiwibi-more [label]="tile.more" [actions]="tile.actions" />
            </div>
            <div class="what"><strong><i class="bi" [class]="tile.shown.icon" aria-hidden="true"></i>{{ tile.shown.name }}</strong><small>{{ tile.shown.text }}</small></div>
            @if (held() === tile.key) { <span class="here">{{ '{{name}} ira ici' | translate: { name: tile.shown.name } }}</span> }
          </li>
        }
      </ul>
    } @else {
      <p class="mb-0">{{ 'Votre accueil ne montre plus que « À regarder ». Choisissez ce que vous voulez y voir.' | translate }}</p>
    }
    @if (board.left() > 0) { <p class="small text-secondary mb-0">{{ full }}</p> }
    <kiwibi-board-legend [widgets]="board.widgets()" />
    <div><button type="button" class="btn btn-link px-0" (click)="board.reset()"><i class="bi bi-arrow-counterclockwise me-2" aria-hidden="true"></i>{{ "Revenir à l'accueil d'origine" | translate }}</button></div>
    @if (ghost(); as one) {
      <div class="card kb-tile kb-board-ghost {{ one.nature }}" [style.left.px]="at().x - 22" [style.top.px]="at().y - 22" aria-hidden="true"><strong><i class="bi" [class]="one.shown.icon"></i>{{ one.shown.name }}</strong></div>
    }
  `,
})
export class HomeEditor {
  protected readonly board = inject(HomeBoard);
  private readonly dialogs = inject(Dialogs);
  private readonly scenes = inject(SceneActions);
  private readonly host = inject<ElementRef<HTMLElement>>(ElementRef);
  private readonly injector = inject(Injector);
  protected readonly width = boardWidth();
  protected readonly full = t('{{count}} widgets au plus : retirez-en pour en voir d\'autres.', { count: maxWidgets });

  /** Le widget que l'on déplace, et où est le pointeur. */
  protected readonly held = signal<string | null>(null);
  protected readonly at = signal({ x: 0, y: 0 });
  /** L'ordre des éléments de la page au début du geste : les déplacer vraiment couperait le geste d'un doigt. */
  private frozen = new Map<string, number>();
  private last = { x: 0, y: 0 };
  private frame = 0;

  protected readonly tiles = computed(() => {
    const widgets = this.board.widgets();
    const tiles = arrange(widgets.map((w) => cellOf(w, rowsOf(w, this.board), this.width())), this.width().columns).map((box, index) => {
      const shown = this.board.describe(box.item) ?? { name: '', text: '', icon: '' };
      return {
        key: keyOfWidget(box.item), nature: natureOf(box.item.kind), shown, area: `${box.row + 1} / ${box.column + 1} / span ${box.height} / span ${box.width}`,
        move: t('Déplacer « {{name}} », place {{place}} sur {{count}}', { name: shown.name, place: index + 1, count: widgets.length }),
        more: t('Taille de « {{name}} », ou le retirer', { name: shown.name }), actions: this.actions(box.item),
      };
    });
    return this.held() ? tiles.sort((a, b) => this.frozen.get(a.key)! - this.frozen.get(b.key)!) : tiles;
  });
  protected readonly ghost = computed(() => this.tiles().find((tile) => tile.key === this.held()));

  constructor() {
    inject(DestroyRef).onDestroy(() => cancelAnimationFrame(this.frame));
  }

  protected async choose(): Promise<void> {
    const { WidgetChooser } = await import('./widget-chooser');
    const { creating } = await this.dialogs.open(WidgetChooser, { board: this.board });
    if (!creating) return;
    const scene = await this.scenes.edit(null);
    if (scene) this.board.add({ kind: 'scene', size: 1, id: scene.id });
    await this.choose();
  }

  protected take(event: PointerEvent, key: string): void {
    if (event.button) return;
    event.preventDefault();
    (event.currentTarget as HTMLElement).setPointerCapture(event.pointerId);
    this.frozen = new Map(this.tiles().map((tile, index) => [tile.key, index]));
    this.at.set({ x: event.clientX, y: event.clientY });
    this.last = { x: event.clientX, y: event.clientY + scrollY };
    this.held.set(key);
    const slide = () => {
      if (!this.held()) return;
      const { y } = this.at();
      const by = y < edge ? -8 : y > innerHeight - edge ? 8 : 0;
      if (by) {
        scrollBy(0, by);
        this.hover();
      }
      this.frame = requestAnimationFrame(slide);
    };
    this.frame = requestAnimationFrame(slide);
  }

  protected follow(event: PointerEvent): void {
    if (!this.held()) return;
    this.at.set({ x: event.clientX, y: event.clientY });
    this.hover();
  }

  protected drop(): void {
    cancelAnimationFrame(this.frame);
    this.held.set(null);
  }

  /** La poignée choisie, chaque flèche déplace d'une place ; elle garde la main pour continuer. */
  protected press(event: KeyboardEvent, key: string): void {
    const by = ({ ArrowLeft: -1, ArrowUp: -1, ArrowRight: 1, ArrowDown: 1 } as Record<string, number>)[event.key];
    if (!by) return;
    event.preventDefault();
    this.board.move(key, Math.max(0, Math.min(this.board.widgets().length - 1, this.place(key) + by)));
    afterNextRender(() => this.host.nativeElement.querySelector<HTMLElement>(`[data-key="${key}"] .kb-grip`)?.focus(), { injector: this.injector });
  }

  /** Le widget sous le pointeur cède sa place. */
  private hover(): void {
    const { x, y } = this.at();
    if (Math.hypot(x - this.last.x, y + scrollY - this.last.y) < step) return;
    const over = document.elementFromPoint(x, y)?.closest<HTMLElement>('.kb-board.editing > [data-key]')?.dataset['key'];
    if (!over || over === this.held()) return;
    this.last = { x, y: y + scrollY };
    this.board.move(this.held()!, this.place(over));
  }

  private place(key: string): number {
    return this.board.widgets().findIndex((w) => keyOfWidget(w) === key);
  }

  private actions(widget: HomeWidget): MenuAction[] {
    return [
      ...sizesOf(widget.kind).map((size) => ({
        icon: widget.size === size ? 'bi-check-circle-fill' : 'bi-circle', name: t(sizeNames[size]), run: () => this.board.resize(widget, size),
        label: widget.size === size ? t('{{size}}, taille actuelle', { size: t(sizeNames[size]) }) : undefined,
      })),
      { icon: 'bi-x-circle', name: t('Retirer de mon accueil'), danger: true, run: () => this.board.remove(widget) },
    ];
  }
}
