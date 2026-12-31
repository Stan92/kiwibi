import { Component, OnInit, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { TranslatePipe } from '@ngx-translate/core';
import { PageError } from '../../core/errors';
import { HouseMode, Modes, PlaceMode, modeName } from '../../core/modes';
import { localZone } from '../../core/schedules';
import { Scene, Scenes } from '../../core/scenes';
import { t } from '../../core/translation';
import { DialogBase } from '../../shared/dialog-base';
import { DialogFrame } from '../../shared/dialog-frame';
import { TimeField } from '../../shared/time-field';

/** Ce que fait un mode : l'ambiance qu'il lance, et, pour la nuit, ses heures. */
@Component({
  imports: [DialogFrame, FormsModule, TimeField, TranslatePipe],
  template: `
    <kiwibi-dialog [heading]="heading" [busy]="busy()" [error]="error()" (save)="save()" (cancel)="close()">
      <div class="d-grid gap-3">
        <div>
          <label class="form-label" for="mode-scene">{{ 'Lancer une ambiance en entrant dans ce mode' | translate }}</label>
          <select id="mode-scene" class="form-select" aria-describedby="mode-scene-help" [ngModel]="scene()" (ngModelChange)="scene.set($event)">
            <option value="">{{ 'Aucune' | translate }}</option>
            @for (one of choices; track one.id) {
              <option [value]="one.id">{{ one.name }}</option>
            }
          </select>
          <div class="form-text" id="mode-scene-help">
            @if (choices.length) { {{ 'Vos lampes et appareils se règlent alors comme dans cette ambiance.' | translate }} }
            @else { {{ "Aucune ambiance dans ce lieu pour l'instant : elles se créent sur l'accueil." | translate }} }
          </div>
        </div>
        @if (mode === 'night') {
          <div>
            <label class="form-check form-switch">
              <input type="checkbox" role="switch" class="form-check-input" [ngModel]="timed()" (ngModelChange)="timed.set($event)" />
              <span class="form-check-label">{{ 'Passer en « Nuit » tout seul' | translate }}</span>
            </label>
            @if (timed()) {
              <div class="row g-2 mt-1">
                <div class="col-6">
                  <span class="form-label d-block" aria-hidden="true">{{ 'De' | translate }}</span>
                  <kiwibi-time [label]="'De' | translate" [ngModel]="from()" (ngModelChange)="from.set($event)" />
                </div>
                <div class="col-6">
                  <span class="form-label d-block" aria-hidden="true">{{ 'À' | translate }}</span>
                  <kiwibi-time [label]="'À' | translate" [ngModel]="to()" (ngModelChange)="to.set($event)" />
                </div>
              </div>
            }
            <div class="form-text">{{ "L'heure ne fait passer que de « Présent » à « Nuit », et de « Nuit » à « Présent ». Une maison en « Absent » ou « Vacances » y reste." | translate }}</div>
          </div>
        }
      </div>
    </kiwibi-dialog>
  `,
})
export class ModeSettingsDialog extends DialogBase implements OnInit {
  place!: PlaceMode;
  mode!: HouseMode;

  private readonly modes = inject(Modes);
  private readonly scenes = inject(Scenes);
  protected heading = '';
  protected choices: Scene[] = [];
  protected readonly scene = signal('');
  protected readonly timed = signal(false);
  protected readonly from = signal('23:00');
  protected readonly to = signal('07:00');

  ngOnInit(): void {
    const settings = this.place.settings!;
    this.heading = t('Mode « {{mode}} »', { mode: modeName(this.mode) });
    this.choices = (this.scenes.all() ?? []).filter((one) => one.placeId === this.place.placeId);
    const chosen = settings.scenes[this.mode] ?? '';
    // Une ambiance à la corbeille n'est plus dans la liste.
    this.scene.set(this.choices.some((one) => one.id === chosen) ? chosen : '');
    this.timed.set(!!settings.nightFrom);
    if (settings.nightFrom) this.from.set(settings.nightFrom);
    if (settings.nightTo) this.to.set(settings.nightTo);
  }

  protected save(): Promise<void> {
    return this.run(async () => {
      const settings = { ...this.place.settings!, scenes: { ...this.place.settings!.scenes } };
      if (this.scene()) settings.scenes[this.mode] = this.scene();
      else delete settings.scenes[this.mode];
      if (this.mode === 'night') {
        if (this.timed() && (!this.from() || !this.to())) throw new PageError(t('Donnez le début et la fin de la nuit.'));
        [settings.nightFrom, settings.nightTo, settings.timeZone] = this.timed() ? [this.from(), this.to(), localZone()] : [null, null, settings.timeZone];
      }
      await this.modes.save(this.place.placeId, settings);
    });
  }
}
