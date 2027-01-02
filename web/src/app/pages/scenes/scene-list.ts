import { Component, computed, inject } from '@angular/core';
import { TranslatePipe } from '@ngx-translate/core';
import { Clock } from '../../core/clock';
import { localPages } from '../../core/local-pages';
import { Park } from '../../core/park';
import { Scenes, lookOf, maxPerPlace } from '../../core/scenes';
import { Session } from '../../core/session';
import { t } from '../../core/translation';
import { MenuAction, MoreMenu } from '../../shared/more-menu';
import { Pager } from '../../shared/pager';
import { SceneActions } from './scene-actions';

/** Toutes les ambiances, dans « Automatismes » : les lancer, en créer, les changer. L'accueil montre celles que chacun y met. */
@Component({
  selector: 'kiwibi-scenes',
  imports: [MoreMenu, Pager, TranslatePipe],
  template: `
    @if (!tiles().length && scenes.all() && !session.canManage()) {
      <p class="text-secondary mb-0">{{ 'Aucune ambiance pour le moment.' | translate }}</p>
    } @else if (scenes.all()) {
      <section aria-labelledby="scenes-title">
        <h2 class="h3 mb-2" id="scenes-title">{{ 'Ambiances' | translate }}</h2>
        <div class="kb-scenes">
          @for (tile of pages.rows(); track tile.scene.id) {
            <div class="card kb-scene">
              <div class="d-flex align-items-center">
                <button type="button" class="kb-scene-run" [attr.aria-label]="labels.run(tile.scene.name)" (click)="actions.launch(tile.scene)">
                  <span class="kb-kind {{ tile.look.tone }}" aria-hidden="true"><i class="bi" [class]="tile.look.icon"></i></span>
                  <span class="kb-shrink">
                    <strong class="d-block text-break">{{ tile.scene.name }}</strong>
                    @if (tile.place) { <span class="small text-secondary text-break">{{ tile.place }}</span> }
                  </span>
                </button>
                @if (session.canManage()) { <kiwibi-more [label]="labels.more(tile.scene.name)" [actions]="tile.actions" /> }
              </div>
              @if (tile.back) {
                <button type="button" class="kb-scene-back" [attr.aria-label]="labels.back(tile.scene.name)" (click)="actions.launch(tile.scene, true)">
                  <i class="bi bi-arrow-counterclockwise" aria-hidden="true"></i>{{ 'Remettre comme avant' | translate }}
                </button>
              }
            </div>
          }
          @if (session.canManage()) {
            <button type="button" class="kb-scene-new" [disabled]="actions.busy()" (click)="actions.edit(null)">
              <i class="bi bi-plus-lg" aria-hidden="true"></i>
              <span>{{ 'Créer une ambiance' | translate }}@if (!tiles().length) { <small class="d-block text-secondary">{{ "Plusieurs lampes et appareils réglés d'un seul geste." | translate }}</small> }</span>
            </button>
          }
        </div>
        @if (pages.total() > pages.size) {
          <kiwibi-pager [label]="'ambiances' | translate" [current]="pages.page()" [total]="pages.total()" [size]="pages.size" (choose)="pages.choose($event)" />
        }
      </section>
    }
  `,
})
export class SceneList {
  private readonly clock = inject(Clock);
  private readonly park = inject(Park);
  protected readonly actions = inject(SceneActions);
  protected readonly scenes = inject(Scenes);
  protected readonly session = inject(Session);

  protected readonly labels = {
    run: (name: string) => t('Lancer « {{name}} »', { name }), more: (name: string) => t('Autres actions pour {{name}}', { name }),
    back: (name: string) => t('« {{name}} » : remettre comme avant', { name }),
  };

  /** Par lieu, dans l'ordre où elles ont été créées. */
  protected readonly tiles = computed(() => {
    const places = this.park.places() ?? [];
    const order = new Map(places.map((p, i) => [p.id, i]));
    const all = (this.scenes.all() ?? []).filter((s) => order.has(s.placeId)).sort((a, b) => order.get(a.placeId)! - order.get(b.placeId)!);
    return all.map((scene) => ({
      scene, look: lookOf(scene.icon), place: places.length > 1 ? this.park.placeName(scene.placeId) : null,
      back: !!scene.backUntil && Date.parse(scene.backUntil) > this.clock.now(),
      actions: [
        { icon: 'bi-pencil', name: t('Modifier'), label: t('Modifier {{name}}', { name: scene.name }), run: () => this.actions.edit(scene) },
        { icon: 'bi-trash', name: t('Mettre à la corbeille'), label: t('Mettre {{name}} à la corbeille', { name: scene.name }), danger: true, run: () => this.actions.remove(scene) },
      ] satisfies MenuAction[],
    }));
  });
  protected readonly pages = localPages(this.tiles, maxPerPlace);
}
