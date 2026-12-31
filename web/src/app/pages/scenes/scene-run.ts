import { HttpClient } from '@angular/common/http';
import { Component, OnInit, computed, effect, inject, signal, untracked } from '@angular/core';
import { TranslatePipe } from '@ngx-translate/core';
import { firstValueFrom } from 'rxjs';
import { Catalog } from '../../core/catalog';
import { Clock } from '../../core/clock';
import { errorMessage } from '../../core/errors';
import { DeviceCommand } from '../../core/models';
import { refreshOnChange } from '../../core/refresh';
import { LineState, Scene, SceneResult, Scenes, lookOfSteps, stateOfLine } from '../../core/scenes';
import { mark, t } from '../../core/translation';
import { DialogBase } from '../../shared/dialog-base';
import { DialogFrame } from '../../shared/dialog-frame';
import { Swatch } from '../../shared/swatch';
import { SceneLook } from './scene-look';

const marks: Record<LineState, { icon: string; name: string }> = {
  done: { icon: 'bi-check-circle-fill', name: mark('Fait') },
  same: { icon: 'bi-check-circle-fill', name: mark("C'était déjà ainsi") },
  waiting: { icon: 'bi-hourglass-split', name: mark('En cours') },
  failed: { icon: 'bi-x-circle-fill', name: mark('Sans succès') },
};

/** Lance une ambiance, ou remet comme avant, et dit ce que chaque appareil en a fait. */
@Component({
  imports: [DialogFrame, SceneLook, Swatch, TranslatePipe],
  template: `
    <kiwibi-dialog [heading]="heading()" [label]="'Fermer' | translate" [closeOnly]="true" [error]="error()" (save)="close()" (cancel)="close()">
      @if (rows(); as lines) {
        @if (lines.length) {
          <ul class="kb-scene-lines" [attr.aria-label]="'Résultat' | translate" aria-live="polite">
            @for (row of lines; track $index) {
              <li class="line">
                <kiwibi-scene-look [look]="row.look" />
                <span class="kb-shrink flex-grow-1">
                  <strong class="d-block text-break">{{ row.name }}</strong>
                  @if (row.error) { <span class="small kb-scene-error">{{ row.error }}</span> }
                  @else { <span class="small text-secondary">{{ row.look.text }}@if (row.look.color; as color) { <kiwibi-swatch [color]="color" /> }</span> }
                </span>
                <i class="bi kb-scene-mark {{ row.state }} {{ row.mark.icon }}" role="img" [attr.aria-label]="row.mark.name | translate" [title]="row.mark.name | translate"></i>
              </li>
            }
          </ul>
        } @else {
          <p class="mb-0">{{ "Il n'y avait rien à remettre." | translate }}</p>
        }
      } @else if (!error()) {
        <p class="text-secondary mb-0" role="status">{{ 'Un instant…' | translate }}</p>
      }
      @if (minutes(); as left) {
        <p class="kb-hint mt-3 mb-2"><i class="bi bi-info-circle" aria-hidden="true"></i><span>{{ left > 1 ? ('« Remettre comme avant » reste proposé pendant {{count}} minutes.' | translate: { count: left }) : ('« Remettre comme avant » reste proposé pendant 1 minute.' | translate) }}</span></p>
        <button type="button" class="btn btn-plain w-100" [disabled]="busy()" (click)="go(true)"><i class="bi bi-arrow-counterclockwise me-2" aria-hidden="true"></i>{{ 'Remettre comme avant' | translate }}</button>
      }
    </kiwibi-dialog>
  `,
})
export class SceneRunDialog extends DialogBase implements OnInit {
  scene!: Scene;
  /** Remettre comme avant, au lieu de lancer. */
  undo = false;
  /** Déjà lancée, par une fiche de Kiwa : il ne reste qu'à dire ce que cela donne. */
  launched: SceneResult | null = null;

  private readonly http = inject(HttpClient);
  private readonly catalog = inject(Catalog);
  private readonly clock = inject(Clock);
  private readonly scenes = inject(Scenes);

  private readonly result = signal<SceneResult | null>(null);
  private readonly states = signal<Record<string, DeviceCommand['status']>>({});
  protected readonly heading = signal('');

  protected readonly rows = computed(() => this.result()?.lines.map((line) => {
    const state = stateOfLine(line, this.states());
    const device = line.steps.find((s) => s.deviceId)?.deviceId;
    return { name: line.name, error: line.error, look: lookOfSteps(line.steps, this.catalog.of(device)), state, mark: marks[state] };
  }) ?? null);

  protected readonly minutes = computed(() => {
    const until = this.result()?.backUntil;
    // L'heure de la page retarde un peu : jamais plus que ce que Kiwibi accorde.
    return until ? Math.min(10, Math.max(0, Math.ceil((Date.parse(until) - this.clock.now()) / 60_000))) : 0;
  });

  constructor() {
    super();
    refreshOnChange(() => void this.follow(), 1000);
    // Une annonce manquée ne laisse pas une ligne en attente.
    effect(() => {
      this.clock.now();
      untracked(() => void this.follow());
    });
  }

  ngOnInit(): void {
    if (!this.launched) return void this.go(this.undo);
    this.heading.set(this.scene.name);
    this.result.set(this.launched);
    void this.follow();
  }

  protected async go(undo: boolean): Promise<void> {
    if (this.busy()) return;
    this.busy.set(true);
    this.error.set(null);
    this.heading.set(undo ? t('« {{name}} » : comme avant', { name: this.scene.name }) : this.scene.name);
    try {
      const result = await this.scenes.run(this.scene.id, undo);
      this.states.set({});
      this.result.set(result);
      await this.follow();
    } catch (error) {
      this.error.set(errorMessage(error));
    } finally {
      this.busy.set(false);
    }
  }

  private async follow(): Promise<void> {
    const waiting = this.result()?.lines.flatMap((l) => l.commands).filter((id) => ['pending', 'sent'].includes(this.states()[id] ?? 'pending')) ?? [];
    if (!waiting.length) return;
    const found = await firstValueFrom(this.http.get<{ id: string; status: DeviceCommand['status'] }[]>('/api/commands', { params: { id: waiting } })).catch(() => []);
    this.states.update((all) => ({ ...all, ...Object.fromEntries(found.map(({ id, status }) => [id, status])) }));
  }
}
