import { Component, OnInit, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { TranslatePipe } from '@ngx-translate/core';
import { Catalog } from '../../core/catalog';
import { Park } from '../../core/park';
import { Rooms } from '../../core/rooms';
import { Scene, SceneStep, SceneThing, Scenes, grouped, isFirst, keyOfThing, lookOfSteps, sceneIcons, titleOf } from '../../core/scenes';
import { t } from '../../core/translation';
import { DialogBase } from '../../shared/dialog-base';
import { DialogFrame } from '../../shared/dialog-frame';
import { Swatch } from '../../shared/swatch';
import { SceneFields } from './scene-fields';
import { SceneLook } from './scene-look';

/**
 * Créer une ambiance, ou la changer. D'abord quels appareils : Kiwibi reprend leurs réglages du moment. Puis son nom,
 * son icône, et chaque réglage si l'on veut autre chose que ce qui est.
 */
@Component({
  imports: [DialogFrame, FormsModule, SceneFields, SceneLook, Swatch, TranslatePipe],
  template: `
    <kiwibi-dialog
      [heading]="scene ? ('Modifier l\\'ambiance' | translate) : ('Créer une ambiance' | translate)" [label]="step() === 1 ? ('Continuer' | translate) : ('Enregistrer' | translate)"
      [back]="step() === 2" [error]="error()" [busy]="busy() || !chosen().length" (previous)="step.set(1)" (save)="step() === 1 ? go() : store(false)" (cancel)="close()"
    >
      @if (step() === 1) {
        @if (places().length > 1 && !scene) {
          <div class="mb-3">
            <label class="form-label" for="scene-place">{{ 'Lieu' | translate }}</label>
            <select id="scene-place" class="form-select" #site (change)="place.set(site.value)">
              @for (one of places(); track one.id) { <option [value]="one.id" [selected]="one.id === place()">{{ one.name }}</option> }
            </select>
          </div>
        }
        <h3 class="h4" id="scene-which">{{ 'Quels appareils ?' | translate }}</h3>
        <p class="text-secondary">{{ scene ? ('Un appareil ajouté entre avec ses réglages du moment.' | translate) : ("Mettez d'abord la pièce comme vous l'aimez : Kiwibi reprend les réglages du moment." | translate) }}</p>
        @if (lost()) {
          <p class="kb-hint"><i class="bi bi-info-circle" aria-hidden="true"></i><span>{{ "Un appareil de cette ambiance n'est plus dans ce lieu : il en sera retiré." | translate }}</span></p>
        }
        @for (list of lists(); track list.more) {
          @if (list.more) {
            <button type="button" class="btn btn-link px-0 my-2" [attr.aria-expanded]="unfolded()" (click)="unfolded.set(!unfolded())">
              <i class="bi me-1" [class]="unfolded() ? 'bi-chevron-up' : 'bi-chevron-down'" aria-hidden="true"></i>{{ 'Autres réglages' | translate }} ({{ list.rows.length }})
            </button>
          }
          @if (!list.more || unfolded()) {
            <ul class="kb-scene-lines" [attr.aria-labelledby]="list.more ? null : 'scene-which'" [attr.aria-label]="list.more ? ('Autres réglages' | translate) : null">
              @for (row of list.rows; track row.key) {
                <li>
                  <label>
                    <input type="checkbox" class="form-check-input" [checked]="row.taken" (change)="toggle(row.thing)" />
                    <kiwibi-scene-look [look]="row.look" [kind]="row.thing.kind" />
                    <span class="kb-shrink flex-grow-1">
                      <strong class="d-block text-break">{{ row.title }}</strong>
                      <span class="small text-secondary">{{ row.where }}{{ row.look.text }}@if (row.look.color; as color) { <kiwibi-swatch [color]="color" /> }@if (!row.thing.online) { · {{ 'hors ligne' | translate }}}</span>
                    </span>
                  </label>
                </li>
              }
            </ul>
          }
        } @empty {
          <p class="mb-0">{{ "Aucun appareil de ce lieu n'a de réglage à reprendre." | translate }}</p>
        }
      } @else {
        <div class="mb-3">
          <label class="form-label" for="scene-name">{{ 'Nom' | translate }}</label>
          <input id="scene-name" class="form-control" [ngModel]="name()" (ngModelChange)="name.set($event)" [ngModelOptions]="{ standalone: true }" maxlength="60" autocomplete="off" />
        </div>
        <div class="mb-3">
          <div class="form-label" id="scene-icon">{{ 'Icône' | translate }}</div>
          <div class="kb-scene-icons" role="group" aria-labelledby="scene-icon">
            @for (one of icons; track one.code) {
              <button
                type="button" class="btn btn-plain btn-icon" [class.active]="icon() === one.code" [attr.aria-pressed]="icon() === one.code" [title]="one.name | translate"
                [attr.aria-label]="one.name | translate" (click)="pick(one)"
              ><i class="bi" [class]="one.icon" aria-hidden="true"></i></button>
            }
          </div>
        </div>
        <div class="form-label" id="scene-settings">{{ 'Réglages' | translate }}</div>
        <ul class="kb-scene-lines" aria-labelledby="scene-settings">
          @for (row of chosen(); track row.key; let i = $index) {
            <li>
              <div class="line">
                <kiwibi-scene-look [look]="row.look" [kind]="row.thing.kind" />
                <span class="kb-shrink flex-grow-1">
                  <strong class="d-block text-break">{{ row.title }}</strong>
                  <span class="small text-secondary">{{ row.look.text }}@if (row.look.color; as color) { <kiwibi-swatch [color]="color" /> }</span>
                </span>
                <button type="button" class="btn btn-plain" [attr.aria-expanded]="open() === row.key" [attr.aria-label]="labels.change(row.title)" (click)="open.set(open() === row.key ? null : row.key)">
                  {{ open() === row.key ? ('Fermer' | translate) : ('Changer' | translate) }}
                </button>
              </div>
              @if (open() === row.key) {
                <kiwibi-scene-fields class="p-3 pt-0" [prefix]="'scene-' + i" [thing]="row.thing" [steps]="row.steps" (stepsChange)="change(row.key, $event)" />
              }
            </li>
          }
        </ul>
        <button type="button" class="btn btn-plain w-100 mt-3" [disabled]="busy()" (click)="store(true)"><i class="bi bi-play me-1" aria-hidden="true"></i>{{ 'Enregistrer et lancer' | translate }}</button>
      }
    </kiwibi-dialog>
  `,
})
export class SceneDialog extends DialogBase implements OnInit {
  /** Null : une nouvelle. */
  scene: Scene | null = null;
  things: SceneThing[] = [];
  /** L'ambiance enregistrée. */
  saved: Scene | null = null;
  /** On a demandé de la lancer aussitôt. */
  launch = false;

  private readonly catalog = inject(Catalog);
  private readonly park = inject(Park);
  private readonly rooms = inject(Rooms);
  private readonly scenes = inject(Scenes);

  protected readonly step = signal(1);
  protected readonly place = signal('');
  protected readonly name = signal('');
  protected readonly icon = signal('film');
  protected readonly unfolded = signal(false);
  protected readonly open = signal<string | null>(null);
  private readonly taken = signal<Record<string, SceneStep[]>>({});
  private readonly all = signal<SceneThing[]>([]);
  /** Le nom écrit par une icône : une autre peut le remplacer, jamais un nom tapé. */
  private given = '';

  protected readonly icons = Object.entries(sceneIcons).map(([code, one]) => ({ code, ...one }));
  protected readonly labels = { change: (name: string) => t('Changer {{name}}', { name }) };
  protected readonly places = computed(() => (this.park.places() ?? []).filter((p) => this.all().some((one) => one.placeId === p.id)));

  private readonly rows = computed(() => this.all().filter((one) => one.placeId === this.place()).map((thing) => {
    const key = keyOfThing(thing);
    const steps = this.taken()[key] ?? thing.steps;
    const room = this.rooms.find(thing.roomId)?.name;
    return { key, thing, steps, taken: key in this.taken(), title: titleOf(thing), where: room ? `${room} · ` : '', look: lookOfSteps(steps, this.catalog.of(thing.deviceId)) };
  }));
  protected readonly lists = computed(() => {
    const [first, more] = [this.rows().filter((r) => isFirst(r.thing)), this.rows().filter((r) => !isFirst(r.thing))];
    // Rien que des réglages : ils n'ont pas à être cachés derrière un bouton.
    return first.length ? [{ more: false, rows: first }, ...(more.length ? [{ more: true, rows: more }] : [])] : more.length ? [{ more: false, rows: more }] : [];
  });
  protected readonly chosen = computed(() => this.rows().filter((r) => r.taken));
  protected readonly lost = computed(() => Object.keys(this.taken()).length > this.chosen().length);

  ngOnInit(): void {
    this.all.set(this.things);
    this.place.set(this.scene?.placeId ?? this.places()[0]?.id ?? '');
    if (!this.scene) return;
    this.name.set(this.scene.name);
    this.icon.set(this.scene.icon);
    this.taken.set(grouped(this.scene.steps));
    this.unfolded.set(this.chosen().some((r) => !isFirst(r.thing)));
  }

  protected toggle(thing: SceneThing): void {
    const key = keyOfThing(thing);
    this.taken.update(({ [key]: known, ...others }) => (known ? others : { ...others, [key]: thing.steps }));
  }

  protected go(): void {
    if (!this.name().trim()) this.suggest(this.icon());
    this.step.set(2);
  }

  protected pick({ code }: { code: string }): void {
    this.icon.set(code);
    if (!this.name().trim() || this.name() === this.given) this.suggest(code);
  }

  private suggest(code: string): void {
    this.given = t(sceneIcons[code].name);
    this.name.set(this.given);
  }

  protected change(key: string, steps: SceneStep[]): void {
    this.taken.update((all) => ({ ...all, [key]: steps }));
  }

  protected store(launch: boolean): Promise<void> {
    return this.run(async () => {
      this.saved = await this.scenes.save(this.scene?.id ?? null, {
        placeId: this.place(), name: this.name().trim(), icon: this.icon(), steps: this.chosen().flatMap((r) => r.steps),
      });
      this.launch = launch;
    });
  }
}
