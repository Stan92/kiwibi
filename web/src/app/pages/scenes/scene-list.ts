import { HttpClient } from '@angular/common/http';
import { Component, computed, inject, signal } from '@angular/core';
import { TranslatePipe } from '@ngx-translate/core';
import { firstValueFrom } from 'rxjs';
import { Clock } from '../../core/clock';
import { errorMessage } from '../../core/errors';
import { locale } from '../../core/locale';
import { localPages } from '../../core/local-pages';
import { Park } from '../../core/park';
import { Automations, launching } from '../../core/scenarios';
import { Scene, Scenes, lookOf, maxPerPlace } from '../../core/scenes';
import { Session } from '../../core/session';
import { Toasts } from '../../core/toasts';
import { t } from '../../core/translation';
import { Trash } from '../../core/trash';
import { Dialogs } from '../../shared/dialogs';
import { MenuAction, MoreMenu } from '../../shared/more-menu';
import { Pager } from '../../shared/pager';

/** Les ambiances, sur l'accueil : un toucher les lance. Rien ne s'affiche pour qui n'en a pas et ne peut pas en créer. */
@Component({
  selector: 'kiwibi-scenes',
  imports: [MoreMenu, Pager, TranslatePipe],
  template: `
    @if (tiles().length || (scenes.all() && session.canManage())) {
      <section aria-labelledby="scenes-title">
        <h2 class="h3 mb-2" id="scenes-title">{{ 'Ambiances' | translate }}</h2>
        <div class="kb-scenes">
          @for (tile of pages.rows(); track tile.scene.id) {
            <div class="card kb-scene">
              <div class="d-flex align-items-center">
                <button type="button" class="kb-scene-run" [attr.aria-label]="labels.run(tile.scene.name)" (click)="launch(tile.scene)">
                  <span class="kb-kind {{ tile.look.tone }}" aria-hidden="true"><i class="bi" [class]="tile.look.icon"></i></span>
                  <span class="kb-shrink">
                    <strong class="d-block text-break">{{ tile.scene.name }}</strong>
                    @if (tile.place) { <span class="small text-secondary text-break">{{ tile.place }}</span> }
                  </span>
                </button>
                @if (session.canManage()) { <kiwibi-more [label]="labels.more(tile.scene.name)" [actions]="tile.actions" /> }
              </div>
              @if (tile.back) {
                <button type="button" class="kb-scene-back" [attr.aria-label]="labels.back(tile.scene.name)" (click)="launch(tile.scene, true)">
                  <i class="bi bi-arrow-counterclockwise" aria-hidden="true"></i>{{ 'Remettre comme avant' | translate }}
                </button>
              }
            </div>
          }
          @if (session.canManage()) {
            <button type="button" class="kb-scene-new" [disabled]="busy()" (click)="edit(null)">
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
  private readonly dialogs = inject(Dialogs);
  private readonly http = inject(HttpClient);
  private readonly park = inject(Park);
  private readonly toasts = inject(Toasts);
  private readonly trash = inject(Trash);
  protected readonly scenes = inject(Scenes);
  protected readonly session = inject(Session);

  protected readonly busy = signal(false);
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
        { icon: 'bi-pencil', name: t('Modifier'), label: t('Modifier {{name}}', { name: scene.name }), run: () => this.edit(scene) },
        { icon: 'bi-trash', name: t('Mettre à la corbeille'), label: t('Mettre {{name}} à la corbeille', { name: scene.name }), danger: true, run: () => this.remove(scene) },
      ] satisfies MenuAction[],
    }));
  });
  protected readonly pages = localPages(this.tiles, maxPerPlace);

  /** Les fenêtres ne sont chargées que si l'on s'en sert. */
  protected async launch(scene: Scene, undo = false): Promise<void> {
    const { SceneRunDialog } = await import('./scene-run');
    await this.dialogs.open(SceneRunDialog, { scene, undo });
  }

  protected async edit(scene: Scene | null): Promise<void> {
    if (this.busy()) return;
    this.busy.set(true);
    try {
      const [{ SceneDialog }, things] = await Promise.all([import('./scene-dialog'), this.scenes.things()]);
      this.busy.set(false);
      const { launch } = await this.dialogs.open(SceneDialog, { scene, things });
      if (launch) await this.launch(launch);
    } catch (error) {
      this.toasts.failure(errorMessage(error));
    } finally {
      this.busy.set(false);
    }
  }

  private async remove(scene: Scene): Promise<void> {
    // Sans leur liste, on ne confirme pas à l'aveugle : ces automatismes s'arrêteront.
    let using: string[];
    try {
      using = launching(scene, await firstValueFrom(this.http.get<Automations>('/api/automations')));
    } catch (error) {
      this.toasts.failure(errorMessage(error));
      return;
    }
    const names = new Intl.ListFormat(locale()).format(using);
    const stopped = !using.length ? '' : ' ' + (using.length === 1 ? t("Un automatisme la lance et s'arrêtera : {{names}}.", { names })
      : t("{{count}} automatismes la lancent et s'arrêteront : {{names}}.", { count: using.length, names }));
    void this.trash.put({
      kind: 'scene', id: scene.id, name: scene.name, heading: t('Mettre cette ambiance à la corbeille ?'),
      text: t('« {{name}} » ne pourra plus être lancée.', { name: scene.name }) + stopped, url: `/api/scenes/${scene.id}`, after: () => this.scenes.reload(),
    });
  }
}
