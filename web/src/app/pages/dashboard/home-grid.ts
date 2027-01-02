import { Component, ElementRef, afterRenderEffect, computed, inject } from '@angular/core';
import { TranslatePipe } from '@ngx-translate/core';
import { arrange } from '../../core/home-grid';
import { HomeWidget, keyOfWidget, natureOf } from '../../core/home-layout';
import { SceneActions } from '../scenes/scene-actions';
import { BoardLegend } from './board-legend';
import { boardWidth, cellOf } from './board-columns';
import { HomeBoard } from './home-board';
import { ChartWidget } from './widgets/chart-widget';
import { FaultsWidget } from './widgets/faults-widget';
import { FavoriteWidget } from './widgets/favorite-widget';
import { MapWidget } from './widgets/map-widget';
import { ModeWidget } from './widgets/mode-widget';
import { PhotoWidget } from './widgets/photo-widget';
import { RoomWidget, heightOfRoom } from './widgets/room-widget';
import { SceneWidget } from './widgets/scene-widget';
import { TodayWidget } from './widgets/today-widget';
import { ValueWidget } from './widgets/value-widget';
import { WeatherWidget } from './widgets/weather-widget';

/** Une rangée de la grille, et l'écart qui la suit, en points ; comme .kb-board dans les styles. */
const row = 74;

/** Hauteur d'un widget, en rangées : basses, pour que chacun soit presque à la hauteur de son contenu. */
export function rowsOf(widget: HomeWidget, board: HomeBoard): number {
  switch (widget.kind) {
    case 'room': {
      const card = board.card(widget);
      return card ? Math.ceil(heightOfRoom(card) / row) : 2;
    }
    // Son titre, ses événements, ses liens.
    case 'today':
      return Math.ceil((105 + (board.events()?.items.length || 0.4) * 85) / row);
    case 'faults':
      return Math.ceil((84 + (board.home()?.faults.first.length || 1) * 42) / row);
    case 'photo': case 'map': case 'chart':
      return 4;
    case 'new-scene':
      return 1;
    default:
      return 2;
  }
}

/** Les widgets de l'accueil : une seule grille, toutes familles mêlées, sans vide entre eux. Le liseré de chacun dit ce qu'il est. */
@Component({
  selector: 'kiwibi-home-grid',
  imports: [BoardLegend, ChartWidget, FaultsWidget, FavoriteWidget, MapWidget, ModeWidget, PhotoWidget, RoomWidget, SceneWidget, TodayWidget, TranslatePipe, ValueWidget, WeatherWidget],
  template: `
    <ul class="kb-board" [class.narrow]="width().columns === 2">
      @for (tile of tiles(); track tile.key) {
        <li class="card kb-tile {{ tile.nature }} {{ tile.widget.kind }}" [style.grid-area]="tile.area" [attr.id]="tile.anchor" [attr.aria-label]="tile.shown.name">
          @switch (tile.widget.kind) {
            @case ('mode') { <kiwibi-mode-widget [placeId]="tile.widget.placeId!" [name]="tile.shown.name" [where]="board.placeOf(tile.widget.placeId!)" /> }
            @case ('scene') { <kiwibi-scene-widget [id]="tile.widget.id!" [shown]="tile.shown" /> }
            @case ('favorite') { <kiwibi-favorite-widget [id]="tile.widget.id!" [size]="tile.widget.size" /> }
            @case ('room') { @if (board.card(tile.widget); as card) { <kiwibi-room-widget [card]="card" [shown]="tile.shown" /> } }
            @case ('value') { @if (board.device(tile.widget.deviceId); as device) { <kiwibi-value-widget [device]="device" [metric]="tile.widget.metric!" [name]="tile.shown.name" /> } }
            @case ('chart') {
              <!-- Ce qui se lit ou se dessine attend d'être à l'écran. -->
              @defer (on viewport) {
                @if (board.device(tile.widget.deviceId); as device) { <kiwibi-chart-widget [device]="device" [metric]="tile.widget.metric!" [name]="tile.shown.name" /> }
              } @placeholder { <div class="kb-tile-wait"></div> }
            }
            @case ('photo') {
              @defer (on viewport) {
                @if (board.device(tile.widget.deviceId); as device) { <kiwibi-photo-widget [device]="device" /> }
              } @placeholder { <div class="kb-tile-wait"></div> }
            }
            @case ('weather') {
              @defer (on viewport) { <kiwibi-weather-widget [placeId]="tile.widget.placeId!" [place]="tile.shown.name" /> } @placeholder { <div class="kb-tile-wait"></div> }
            }
            @case ('map') {
              @defer (on viewport) { <kiwibi-map-widget /> } @placeholder { <div class="kb-tile-wait"></div> }
            }
            @case ('today') { <kiwibi-today-widget [events]="board.events() ?? null" [failed]="board.eventsFailed()" [problems]="board.home()?.problems ?? 0" /> }
            @case ('faults') { <kiwibi-faults-widget [summary]="board.home()?.faults ?? null" /> }
            @case ('new-scene') {
              <button type="button" class="kb-scene-new" [disabled]="scenes.busy()" (click)="scenes.edit(null)">
                <i class="bi bi-plus-lg" aria-hidden="true"></i>
                <span>{{ 'Créer une ambiance' | translate }}<small class="d-block text-secondary">{{ "Plusieurs lampes et appareils réglés d'un seul geste." | translate }}</small></span>
              </button>
            }
          }
        </li>
      }
    </ul>
    <kiwibi-board-legend [widgets]="board.widgets()" />
  `,
})
export class HomeGrid {
  protected readonly board = inject(HomeBoard);
  protected readonly scenes = inject(SceneActions);
  private readonly host = inject<ElementRef<HTMLElement>>(ElementRef);
  protected readonly width = boardWidth();

  protected readonly tiles = computed(() => {
    const first = this.board.widgets().find((w) => w.kind === 'favorite');
    return arrange(this.board.widgets().map((w) => cellOf(w, rowsOf(w, this.board), this.width())), this.width().columns).map((box) => ({
      widget: box.item, key: keyOfWidget(box.item), nature: natureOf(box.item.kind), shown: this.board.describe(box.item) ?? { name: '', text: '', icon: '' },
      area: `${box.row + 1} / ${box.column + 1} / span ${box.height} / span ${box.width}`, anchor: box.item === first ? 'favoris' : null,
    }));
  });

  constructor() {
    // Ouvert par le raccourci « Favoris » de l'icône : on y descend une fois qu'ils sont là.
    let arrived = location.hash !== '#favoris';
    afterRenderEffect(() => {
      if (arrived || !this.tiles().some((tile) => tile.anchor)) return;
      arrived = true;
      this.host.nativeElement.querySelector('#favoris')?.scrollIntoView({ block: 'center' });
    });
  }
}
