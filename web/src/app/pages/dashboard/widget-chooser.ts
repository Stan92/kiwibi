import { Component, computed, inject, input, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { TranslatePipe } from '@ngx-translate/core';
import { Catalog } from '../../core/catalog';
import { HomeGroup, HomeWidget, keyOfWidget, maxWidgets, natureOf } from '../../core/home-layout';
import { localPages } from '../../core/local-pages';
import { Park } from '../../core/park';
import { Rooms } from '../../core/rooms';
import { Session } from '../../core/session';
import { t } from '../../core/translation';
import { DialogBase } from '../../shared/dialog-base';
import { DialogFrame } from '../../shared/dialog-frame';
import { Pager } from '../../shared/pager';
import { HomeBoard } from './home-board';

/** Un groupe de widgets à cocher. « every » : l'interrupteur qui les prend tous, et les prochains. */
@Component({
  selector: 'kiwibi-widget-group',
  imports: [Pager, TranslatePipe],
  template: `
    <section class="kb-board-group" role="group" [attr.aria-label]="heading()">
      <div class="head">
        <h3 class="h5 mb-0">{{ heading() }}@if (group() && rows().length) {&ngsp;<small class="text-secondary">{{ '{{count}} sur {{total}}' | translate: { count: taken(), total: rows().length } }}</small> }</h3>
        @if (group(); as one) {
          @if (rows().length) {
            <label class="form-check form-switch m-0">
              <input #all type="checkbox" role="switch" class="form-check-input" [checked]="board().follows().includes(one)" (change)="board().follow(one, all.checked)" />
              <span class="form-check-label">{{ every() }}</span>
            </label>
          }
        }
      </div>
      @for (row of pages.rows(); track row.key) {
        <label class="kb-board-choice {{ row.nature }}" [class.on]="row.on">
          <i class="bi" [class]="row.shown.icon" aria-hidden="true"></i>
          <span><strong>{{ row.shown.name }}</strong><small>{{ row.shown.text }}</small></span>
          <input #box type="checkbox" class="form-check-input" [checked]="row.on" [disabled]="!row.on && full()" (change)="toggle(row.widget, box.checked)" />
        </label>
      }
      @if (pages.total() > pages.size) { <kiwibi-pager [label]="'widgets' | translate" [current]="pages.page()" [total]="pages.total()" [size]="pages.size" (choose)="pages.choose($event)" /> }
      @if (!rows().length && none()) { <p class="text-secondary small mb-0">{{ none() }}</p> }
      <ng-content />
    </section>
  `,
})
export class WidgetGroup {
  readonly board = input.required<HomeBoard>();
  readonly heading = input.required<string>();
  readonly widgets = input.required<HomeWidget[]>();
  readonly group = input<HomeGroup>();
  readonly every = input('');
  /** Pourquoi il n'y a rien à choisir. */
  readonly none = input('');

  protected readonly rows = computed(() => this.widgets().flatMap((widget) => {
    const shown = this.board().describe(widget);
    return shown ? [{ widget, key: keyOfWidget(widget), nature: natureOf(widget.kind), shown, on: this.board().has(widget) }] : [];
  }));
  protected readonly taken = computed(() => this.rows().filter((row) => row.on).length);
  protected readonly full = computed(() => this.board().widgets().length >= maxWidgets);
  protected readonly pages = localPages(() => this.rows(), 12);

  protected toggle(widget: HomeWidget, on: boolean): void {
    if (on) this.board().add(widget);
    else this.board().remove(widget);
  }
}

/** « Choisir les widgets » : tous ceux d'un groupe, ou certains. Ce qui est coché se voit aussitôt derrière ; « Terminé » le garde. */
@Component({
  imports: [DialogFrame, FormsModule, TranslatePipe, WidgetGroup],
  template: `
    @if (adding()) {
      <kiwibi-dialog [heading]="'Ajouter une mesure' | translate" [label]="'Ajouter' | translate" [back]="true" [error]="error()" (previous)="back()" (save)="measure()" (cancel)="close()">
        <label class="form-label" for="board-device">{{ 'Appareil' | translate }}</label>
        <select id="board-device" class="form-select mb-3" [ngModel]="deviceId()" (ngModelChange)="pick($event)">
          <option [ngValue]="null" disabled>{{ 'Choisissez un appareil' | translate }}</option>
          @for (one of measuring(); track one.id) { <option [ngValue]="one.id">{{ one.label }}</option> }
        </select>
        @if (metrics().length) {
          <label class="form-label" for="board-metric">{{ 'Mesure' | translate }}</label>
          <select id="board-metric" class="form-select mb-3" [ngModel]="metric()" (ngModelChange)="metric.set($event)">
            @for (one of metrics(); track one.code) { <option [ngValue]="one.code">{{ one.name }}</option> }
          </select>
        }
        <div class="form-label" id="board-look">{{ 'Comment la voir' | translate }}</div>
        <div class="btn-group w-100" role="group" aria-labelledby="board-look">
          <button type="button" class="btn btn-plain" [class.active]="look() === 'value'" [attr.aria-pressed]="look() === 'value'" (click)="look.set('value')">{{ 'En grand' | translate }}</button>
          <button type="button" class="btn btn-plain" [class.active]="look() === 'chart'" [attr.aria-pressed]="look() === 'chart'" (click)="look.set('chart')">{{ 'La courbe, sur 24 heures' | translate }}</button>
        </div>
      </kiwibi-dialog>
    } @else {
      <kiwibi-dialog [heading]="'Choisir les widgets' | translate" [label]="ready" [closeOnly]="true" (save)="close()" (cancel)="close()">
        <kiwibi-widget-group [board]="board" [heading]="'La maison' | translate" [widgets]="board.offers().modes" [none]="'Aucun lieu ne se sert des modes : allumez-les dans « Modes de la maison ».' | translate" />
        <kiwibi-widget-group
          [board]="board" group="scenes" [heading]="'Mes ambiances' | translate" [every]="'Toutes, et les prochaines' | translate" [widgets]="board.offers().scenes"
          [none]="'Aucune ambiance pour le moment.' | translate"
        >
          @if (session.canManage()) { <button type="button" class="btn btn-link px-0" (click)="create()"><i class="bi bi-plus-lg me-1" aria-hidden="true"></i>{{ 'Créer une ambiance' | translate }}</button> }
        </kiwibi-widget-group>
        <kiwibi-widget-group
          [board]="board" group="favorites" [heading]="'Mes favoris' | translate" [every]="'Tous, et les prochains' | translate" [widgets]="board.offers().favorites"
          [none]="'Aucun favori pour le moment : sur la page d\\'un appareil, touchez « … » près d\\'un réglage.' | translate"
        />
        <kiwibi-widget-group
          [board]="board" group="rooms" [heading]="'Mes pièces' | translate" [every]="'Toutes, et les prochaines' | translate" [widgets]="board.offers().rooms"
          [none]="'Aucune pièce pour le moment.' | translate"
        />
        <kiwibi-widget-group [board]="board" [heading]="'À voir' | translate" [widgets]="views()">
          <button type="button" class="btn btn-link px-0" [disabled]="full()" (click)="adding.set(true)"><i class="bi bi-plus-lg me-1" aria-hidden="true"></i>{{ 'Ajouter une mesure' | translate }}</button>
          @if (!board.placed().length) { <p class="text-secondary small mb-0">{{ "Pour la météo et la carte, placez d'abord un lieu sur la carte." | translate }}</p> }
        </kiwibi-widget-group>
        <p class="small text-secondary mb-0" role="status">{{ count() }}</p>
      </kiwibi-dialog>
    }
  `,
})
export class WidgetChooser extends DialogBase {
  board!: HomeBoard;
  /** On a demandé à créer une ambiance : la fenêtre se ferme, et revient ensuite. */
  creating = false;

  private readonly catalog = inject(Catalog);
  private readonly park = inject(Park);
  private readonly rooms = inject(Rooms);
  protected readonly session = inject(Session);
  protected readonly ready = t("C'est bon");

  protected readonly adding = signal(false);
  protected readonly deviceId = signal<string | null>(null);
  protected readonly metric = signal<string | null>(null);
  protected readonly look = signal<'value' | 'chart'>('value');
  /** Les mesures ajoutées restent à cocher tant que la fenêtre est ouverte, même décochées. */
  private readonly added = signal<HomeWidget[]>([]);

  protected readonly full = computed(() => this.board.widgets().length >= maxWidgets);
  protected readonly count = computed(() => {
    const count = this.board.widgets().length;
    return this.full() ? t("{{count}} widgets : c'est le maximum.", { count }) : count > 1 ? t('{{count}} widgets sur votre accueil', { count }) : count ? t('1 widget sur votre accueil') : t('Aucun widget sur votre accueil');
  });

  protected readonly views = computed((): HomeWidget[] => {
    const cameras = this.board.devices().filter((d) => d.kind.category === 'camera');
    const measures = new Map([...this.added(), ...this.board.widgets().filter((w) => w.kind === 'value' || w.kind === 'chart')].map((w) => [keyOfWidget(w), w]));
    return [
      { kind: 'today', size: 4 }, { kind: 'faults', size: 2 }, { kind: 'map', size: 2 },
      ...this.board.placed().map((p): HomeWidget => ({ kind: 'weather', size: 1, placeId: p.id })),
      ...cameras.map((d): HomeWidget => ({ kind: 'photo', size: 2, deviceId: d.id })),
      ...measures.values(),
    ];
  });

  protected readonly measuring = computed(() => this.board.devices().filter((d) => d.latest.length)
    .sort((a, b) => this.park.placeName(a.placeId).localeCompare(this.park.placeName(b.placeId)) || a.name.localeCompare(b.name))
    .map((d) => ({ id: d.id, label: `${this.rooms.where(d)} · ${d.name}` })));
  protected readonly metrics = computed(() => {
    const words = this.catalog.of(this.deviceId() ?? undefined);
    return (this.board.device(this.deviceId())?.latest ?? []).map((v) => ({ code: v.metric, name: words.name(v.metric) }));
  });

  protected pick(id: string): void {
    this.deviceId.set(id);
    this.error.set(null);
    // La première mesure est choisie d'office : le plus souvent la seule.
    this.metric.set(this.board.devices().find((d) => d.id === id)?.latest[0]?.metric ?? null);
  }

  protected back(): void {
    this.adding.set(false);
    this.error.set(null);
  }

  protected measure(): void {
    if (!this.deviceId() || !this.metric()) return this.error.set(t('Choisissez un appareil et sa mesure.'));
    const widget: HomeWidget = { kind: this.look(), size: this.look() === 'chart' ? 2 : 1, deviceId: this.deviceId(), metric: this.metric() };
    this.board.add(widget);
    this.added.update((all) => [...all, widget]);
    this.back();
  }

  protected create(): void {
    this.creating = true;
    this.close();
  }
}
