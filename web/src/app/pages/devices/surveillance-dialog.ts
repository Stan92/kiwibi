import { HttpClient } from '@angular/common/http';
import { Component, OnInit, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { TranslatePipe } from '@ngx-translate/core';
import { firstValueFrom } from 'rxjs';
import { delayText } from '../../core/alerts';
import { weekDays } from '../../core/catalog';
import { PageError } from '../../core/errors';
import { Device } from '../../core/models';
import { HouseMode, modeOf } from '../../core/modes';
import { localZone } from '../../core/schedules';
import { PauseSlot, Surveillance, SurveillanceRest, dayNames, firstSlot, leaveChoices, maxSlots, overnight } from '../../core/surveillance';
import { mark, t } from '../../core/translation';
import { DialogBase } from '../../shared/dialog-base';
import { DialogFrame } from '../../shared/dialog-frame';
import { TimeField } from '../../shared/time-field';

/** Quand une caméra surveille : selon le mode de la maison, et à quelles heures. */
@Component({
  imports: [DialogFrame, FormsModule, RouterLink, TimeField, TranslatePipe],
  template: `
    <kiwibi-dialog [heading]="heading" [busy]="busy()" [error]="error()" (save)="save()" (cancel)="close()">
      <div class="d-grid gap-4">
        <div>
          @if (rule.mode) {
            <div class="form-label" id="watch-modes">{{ 'Elle surveille toujours en mode' | translate }}</div>
            <div class="kb-chips" role="group" aria-labelledby="watch-modes">
              @for (one of modes; track one.code) {
                <button type="button" class="btn btn-plain" [class.active]="always().includes(one.code)" [attr.aria-pressed]="always().includes(one.code)" (click)="flip(one.code)">
                  <i class="bi me-2" [class]="always().includes(one.code) ? 'bi-check-lg' : one.icon" aria-hidden="true"></i>{{ one.name | translate }}
                </button>
              }
            </div>
            <div class="form-text">{{ "Le mode l'emporte sur les heures : en partant, vous la remettez en surveillance." | translate }}</div>
          } @else {
            <p class="kb-well mb-0">
              {{ 'Pour que la caméra reprenne quand vous partez, utilisez le mode de la maison dans ce lieu.' | translate }}
              <a routerLink="/modes" (click)="close()">{{ 'Régler les modes' | translate }}</a>
            </p>
          }
        </div>

        <div role="radiogroup" aria-labelledby="watch-rest">
          <div class="form-label" id="watch-rest">{{ (rule.mode ? restTitle : plainTitle) | translate }}</div>
          @for (one of rests; track one.code) {
            @if (one.code !== 'pause' || rule.mode || rest() === 'pause') {
              <label class="form-check">
                <input type="radio" name="watch-rest" class="form-check-input" [checked]="rest() === one.code" (change)="choose(one.code)" />
                <span class="form-check-label">{{ one.name | translate }}<small class="d-block text-secondary">{{ one.text | translate }}</small></span>
              </label>
            }
          }
        </div>

        @if (rest() === 'hours') {
          <div class="d-grid gap-3">
            @for (slot of hours(); track $index; let i = $index) {
              <div class="kb-well d-grid gap-2" role="group" [attr.aria-label]="'Plage de pause {{rank}}' | translate: { rank: i + 1 }">
                <div class="btn-group btn-group-sm w-100" role="group" [attr.aria-label]="'Jours' | translate">
                  @for (day of weekDays; track day; let d = $index) {
                    <button
                      type="button" class="btn btn-plain px-0" [class.active]="slot.days.includes('' + (d + 1))" [attr.aria-pressed]="slot.days.includes('' + (d + 1))"
                      [attr.aria-label]="dayNames[d] | translate" (click)="toggle(i, '' + (d + 1))"
                    >{{ day | translate }}</button>
                  }
                </div>
                <div class="d-flex flex-wrap align-items-end gap-3">
                  <div>
                    <span class="form-label d-block" aria-hidden="true">{{ 'De' | translate }}</span>
                    <kiwibi-time [label]="'Début de la pause' | translate" [ngModel]="slot.from" (ngModelChange)="change(i, { from: $event })" />
                  </div>
                  <div>
                    <span class="form-label d-block" aria-hidden="true">{{ 'À' | translate }}</span>
                    <kiwibi-time [label]="'Fin de la pause' | translate" [ngModel]="slot.to" (ngModelChange)="change(i, { to: $event })" />
                  </div>
                  @if (hours().length > 1) {
                    <button type="button" class="btn btn-plain ms-auto" [title]="'Retirer cette plage' | translate" [attr.aria-label]="'Retirer cette plage' | translate" (click)="drop(i)">
                      <i class="bi bi-trash" aria-hidden="true"></i>
                    </button>
                  }
                </div>
                @if (slot.from && slot.to && overnight(slot)) { <div class="small text-secondary">{{ 'Se termine le lendemain.' | translate }}</div> }
              </div>
            }
            @if (hours().length < maxSlots) {
              <button type="button" class="btn btn-plain justify-self-start" (click)="add()"><i class="bi bi-plus-lg me-2" aria-hidden="true"></i>{{ 'Ajouter une plage' | translate }}</button>
            }
          </div>
        }

        @if (rule.mode && rest() !== 'watch') {
          <div>
            <label class="form-label" for="watch-leave">{{ 'Quand vous partez, elle reprend' | translate }}</label>
            <select id="watch-leave" class="form-select" aria-describedby="watch-leave-help" [ngModel]="leave()" (ngModelChange)="leave.set(+$event)">
              @for (minutes of leaves; track minutes) {
                <option [ngValue]="minutes">{{ minutes ? ('{{delay}} après' | translate: { delay: delayText(minutes) }) : ('Tout de suite' | translate) }}</option>
              }
            </select>
            <div class="form-text" id="watch-leave-help">{{ 'Le temps de sortir sans être photographié.' | translate }}</div>
          </div>
        }
        @if (rest() !== 'watch') {
          <p class="small text-secondary mb-0">
            <i class="bi bi-info-circle me-1" aria-hidden="true"></i>{{ 'En pause, Kiwibi ne garde ni mouvement, ni personne, ni leurs photos, et aucune alerte ne part. Une photo demandée et le direct restent possibles.' | translate }}
          </p>
        }
      </div>
    </kiwibi-dialog>
  `,
})
export class SurveillanceDialog extends DialogBase implements OnInit {
  device!: Device;
  rule!: Surveillance;

  private readonly http = inject(HttpClient);
  protected heading = '';
  protected readonly modes = (['away', 'vacation', 'night'] as const).map(modeOf);
  protected readonly restTitle = mark('Le reste du temps');
  protected readonly plainTitle = mark('Quand surveille-t-elle ?');
  protected readonly rests: { code: SurveillanceRest; name: string; text: string }[] = [
    { code: 'watch', name: mark('Elle surveille'), text: mark('Jamais de pause') },
    { code: 'pause', name: mark('Elle est en pause'), text: mark("Rien n'est gardé quand quelqu'un est là") },
    { code: 'hours', name: mark('En pause à certaines heures'), text: mark('Par jour de la semaine') },
  ];
  protected readonly weekDays = weekDays;
  protected readonly dayNames = dayNames;
  protected readonly maxSlots = maxSlots;
  protected readonly overnight = overnight;
  protected readonly delayText = delayText;
  protected leaves = leaveChoices;

  protected readonly always = signal<HouseMode[]>([]);
  protected readonly rest = signal<SurveillanceRest>('watch');
  protected readonly hours = signal<PauseSlot[]>([]);
  protected readonly leave = signal(2);

  ngOnInit(): void {
    this.heading = t('Surveillance de « {{name}} »', { name: this.device.name });
    this.always.set(this.rule.modes);
    this.rest.set(this.rule.rest);
    this.hours.set(this.rule.hours);
    this.leave.set(this.rule.leaveMinutes);
    this.leaves = [...new Set([...leaveChoices, this.rule.leaveMinutes])].sort((a, b) => a - b);
  }

  protected flip(mode: HouseMode): void {
    this.always.update((all) => (all.includes(mode) ? all.filter((one) => one !== mode) : [...all, mode]));
  }

  protected choose(rest: SurveillanceRest): void {
    this.rest.set(rest);
    if (rest === 'hours' && !this.hours().length) this.add();
  }

  protected add(): void {
    this.hours.update((all) => [...all, { ...firstSlot }]);
  }

  protected drop(index: number): void {
    this.hours.update((all) => all.filter((_, i) => i !== index));
  }

  protected change(index: number, part: Partial<PauseSlot>): void {
    this.hours.update((all) => all.map((slot, i) => (i === index ? { ...slot, ...part } : slot)));
  }

  protected toggle(index: number, day: string): void {
    const { days } = this.hours()[index];
    this.change(index, { days: days.includes(day) ? days.replace(day, '') : [...days, day].sort().join('') });
  }

  protected save(): Promise<void> {
    return this.run(() => {
      if (this.rest() === 'hours' && this.hours().some((slot) => !slot.from || !slot.to)) throw new PageError(t('Donnez le début et la fin de chaque plage.'));
      return firstValueFrom(this.http.put(`/api/devices/${encodeURIComponent(this.device.id)}/surveillance`, {
        // Les plages inachevées d'un choix abandonné ne partent pas.
        modes: this.always(), rest: this.rest(), hours: this.rest() === 'hours' ? this.hours() : this.hours().filter((slot) => slot.days && slot.from && slot.to),
        leaveMinutes: this.leave(), timeZone: localZone(),
      }));
    });
  }
}
