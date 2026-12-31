import { Component, OnInit, computed, inject, signal } from '@angular/core';
import { TranslatePipe } from '@ngx-translate/core';
import { PageError } from '../../core/errors';
import { locale } from '../../core/locale';
import { HouseMode, ModePreview, Modes, PlaceMode, isEmpty, modeName, modeOf } from '../../core/modes';
import { SceneResult } from '../../core/scenes';
import { t } from '../../core/translation';
import { DateTimeField } from '../../shared/date-time-field';
import { DialogBase } from '../../shared/dialog-base';
import { DialogFrame } from '../../shared/dialog-frame';

/** Avant de changer de mode : ce qui va se passer. Une maison vide peut aussi avoir une date de retour. */
@Component({
  imports: [DateTimeField, DialogFrame, TranslatePipe],
  template: `
    <kiwibi-dialog [heading]="heading" [label]="same ? ('Enregistrer' | translate) : ('Changer de mode' | translate)" [busy]="busy()" [error]="error()" (save)="save()" (cancel)="close()">
      <div class="d-grid gap-3">
        @if (rows(); as lines) {
          @if (lines.length) {
            <ul class="kb-scene-lines" [attr.aria-label]="'Ce qui va se passer' | translate">
              @for (row of lines; track row.icon) {
                <li class="line">
                  <span class="kb-kind {{ row.tone }}" aria-hidden="true"><i class="bi" [class]="row.icon"></i></span>
                  <span class="kb-shrink">
                    <strong class="d-block text-break">{{ row.title }}</strong>
                    <span class="small text-secondary text-break">{{ row.detail }}</span>
                    @if (row.missed) { <span class="small d-block kb-scene-error">{{ row.missed }}</span> }
                  </span>
                </li>
              }
            </ul>
          } @else if (!same) {
            <p class="mb-0">{{ 'Seul le mode change : aucune ambiance ni aucune alerte ne le suit.' | translate }}</p>
          }
        } @else if (unread()) {
          <p class="mb-0 kb-warning">{{ "Kiwibi n'a pas pu lire ce que ce changement fera." | translate }}</p>
        } @else {
          <p class="text-secondary mb-0" role="status">{{ 'Un instant…' | translate }}</p>
        }
        @if (empty) {
          <div>
            <div class="form-label" id="mode-back">{{ 'Revenir à « Présent »' | translate }}</div>
            <div class="kb-segments" role="group" aria-labelledby="mode-back">
              <button type="button" class="btn btn-plain" [class.active]="!dated()" [attr.aria-pressed]="!dated()" (click)="dated.set(false)">{{ 'À la main' | translate }}</button>
              <button type="button" class="btn btn-plain" [class.active]="dated()" [attr.aria-pressed]="dated()" (click)="dated.set(true)">{{ 'À une date' | translate }}</button>
            </div>
          </div>
          @if (dated()) {
            <div>
              <label class="form-label" for="mode-until">{{ 'Date de retour' | translate }}</label>
              <kiwibi-date-time fieldId="mode-until" [timeLabel]="'retour' | translate" [minDate]="today" [(value)]="until" />
            </div>
          }
        }
      </div>
    </kiwibi-dialog>
  `,
})
export class ModeDialog extends DialogBase implements OnInit {
  place!: PlaceMode;
  mode!: HouseMode;
  /** Ce qu'a donné l'ambiance du mode, une fois changé. */
  launched: { scene: string; run: SceneResult } | null = null;

  private readonly modes = inject(Modes);
  protected readonly today = new Date();
  protected same = false;
  protected empty = false;
  protected heading = '';
  private readonly preview = signal<ModePreview | null>(null);
  protected readonly unread = signal(false);
  protected readonly dated = signal(false);
  protected readonly until = signal<Date | null>(null);

  protected readonly rows = computed(() => {
    const found = this.preview();
    if (!found) return null;
    const list = (names: string[]) => new Intl.ListFormat(locale()).format(names);
    const { scene, changes, missed, starting, stopping, waiting, resuming } = found;
    return [
      ...(scene ? [{
        icon: modeOf(this.mode).icon, tone: modeOf(this.mode).tone, title: t("L'ambiance « {{name}} »", { name: scene }),
        detail: changes.length ? t('Ce qui changerait : {{names}}', { names: list(changes) }) : missed.length ? '' : t('Rien à changer en ce moment'),
        missed: missed.length ? t('Injoignables en ce moment : {{names}}', { names: list(missed) }) : '',
      }] : []),
      ...[
        { names: starting, icon: 'bi-bell', tone: 'temperature', one: t('1 alerte se met à surveiller'), many: t('{{count}} alertes se mettent à surveiller', { count: starting.length }), detail: '' },
        { names: stopping, icon: 'bi-bell-slash', tone: 'other', one: t('1 alerte arrête de surveiller'), many: t('{{count}} alertes arrêtent de surveiller', { count: stopping.length }), detail: '' },
        { names: waiting, icon: 'bi-person-heart', tone: 'other', one: t('« Aucun signe » se met en attente'), many: t('« Aucun signe » se met en attente'), detail: t("Personne à la maison : c'est normal que rien ne bouge") },
        { names: resuming, icon: 'bi-person-check', tone: 'temperature', one: t('« Aucun signe » reprend'), many: t('« Aucun signe » reprend'), detail: t('Le décompte repart de zéro') },
      ].filter((row) => row.names.length).map((row) => ({ icon: row.icon, tone: row.tone, title: row.names.length > 1 ? row.many : row.one, detail: row.detail || list(row.names), missed: '' })),
    ];
  });

  ngOnInit(): void {
    const { place, mode } = this;
    [this.same, this.empty] = [place.mode === mode, isEmpty(mode)];
    this.heading = this.same ? t('« {{mode}} » : la date de retour', { mode: modeName(mode) }) : t('Passer en « {{mode}} » ?', { mode: modeName(mode) });
    const end = this.same && place.until ? new Date(place.until) : null;
    // Des vacances ont le plus souvent une fin : une semaine, pour commencer.
    this.dated.set(!!end || (mode === 'vacation' && !this.same));
    this.until.set(end ?? new Date(this.today.getFullYear(), this.today.getMonth(), this.today.getDate() + (mode === 'vacation' ? 7 : 1), 18));
    // L'avis manquant n'empêche pas de changer de mode.
    this.modes.preview(place.placeId, mode).then((found) => this.preview.set(found), () => this.unread.set(true));
  }

  protected save(): Promise<void> {
    return this.run(async () => {
      const end = this.empty && this.dated() ? this.until() : null;
      if (this.empty && this.dated() && !end) throw new PageError(t('Choisissez une date de retour.'));
      const { run, scene } = await this.modes.change(this.place.placeId, this.mode, end);
      if (run && scene) this.launched = { scene, run };
    });
  }
}
