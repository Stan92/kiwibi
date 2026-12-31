import { httpResource } from '@angular/common/http';
import { Component, computed, inject, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { TranslatePipe } from '@ngx-translate/core';
import { AlertRule } from '../../core/alerts';
import { errorMessage } from '../../core/errors';
import { latest } from '../../core/latest';
import { HouseMode, ModeSettings, Modes, PlaceMode, houseModes, modeName } from '../../core/modes';
import { refreshOnChange, reloader } from '../../core/refresh';
import { Automations } from '../../core/scenarios';
import { Scenes } from '../../core/scenes';
import { Toasts } from '../../core/toasts';
import { t } from '../../core/translation';
import { Band } from '../../shared/band';
import { Dialogs } from '../../shared/dialogs';
import { ModeJournal } from './mode-journal';

/** Ce que font les modes de la maison, lieu par lieu. Pour les administrateurs ; les changer se fait sur l'accueil. */
@Component({
  imports: [Band, ModeJournal, RouterLink, TranslatePipe],
  template: `
    <kiwibi-band [heading]="'Modes de la maison' | translate" />
    <div class="kb-content">
      <p class="kb-hint mb-0">
        <i class="bi bi-info-circle" aria-hidden="true"></i>
        <span>{{ "Un mode dit à Kiwibi où en est la maison. Vous le changez d'un geste ; il ne change jamais parce que votre téléphone s'éloigne." | translate }}</span>
      </p>
      @if (modes.failed()) {
        <div class="kb-alert" role="alert">
          <i class="bi bi-exclamation-triangle" aria-hidden="true"></i>
          <span class="flex-grow-1">{{ "Les modes n'ont pas pu être lus." | translate }}</span>
          <button type="button" class="btn btn-plain" (click)="modes.reload()">{{ 'Réessayer' | translate }}</button>
        </div>
      }
      @for (card of cards(); track card.place.placeId) {
        <section class="card" [attr.aria-label]="card.place.placeName">
          <div class="card-body">
            <h2 class="h3 text-break">{{ card.place.placeName }}</h2>
            <label class="form-check form-switch mb-0">
              <input #on type="checkbox" role="switch" class="form-check-input" [checked]="card.place.enabled" [disabled]="busy()" (change)="save(card.place, { enabled: on.checked }, on)" />
              <span class="form-check-label">{{ 'Se servir des modes ici' | translate }}</span>
            </label>
            @if (!card.place.enabled) {
              <p class="form-text mb-0">{{ "Présent, Absent, Nuit, Vacances : quatre boutons sur l'accueil, pour lancer une ambiance, choisir ce qui surveille et ce qui se déclenche." | translate }}</p>
            }
          </div>
          @if (card.place.enabled) {
            <ul class="kb-rows">
              @for (row of card.rows; track row.mode.code) {
                <li>
                  <span class="kb-kind {{ row.mode.tone }}" aria-hidden="true"><i class="bi" [class]="row.mode.icon"></i></span>
                  <div class="what"><strong>{{ row.mode.name | translate }}</strong><div class="small text-secondary text-break">{{ row.detail }}</div></div>
                  <button type="button" class="btn btn-plain" [attr.aria-label]="settle(row.mode.code)" (click)="edit(card.place, row.mode.code)">{{ 'Régler' | translate }}</button>
                </li>
              }
            </ul>
            <div class="card-body border-top">
              <label class="form-check form-switch">
                <input #kiwa type="checkbox" role="switch" class="form-check-input" [checked]="card.place.settings!.forAssistant" [disabled]="busy()" (change)="save(card.place, { forAssistant: kiwa.checked }, kiwa)" />
                <span class="form-check-label">{{ 'Montrer le mode à Kiwa' | translate }}</span>
              </label>
              <p class="form-text">{{ "Sinon, votre assistant ne sait pas si la maison est vide." | translate }}</p>
              <p class="small text-secondary mb-0">
                {{ "Qui a accès à ce lieu peut changer de mode ; seuls les administrateurs le règlent. Un automatisme peut aussi le changer, ou en dépendre :" | translate }}
                <a routerLink="/automations">{{ 'voir les automatismes' | translate }}</a>.
              </p>
            </div>
            <button type="button" class="kb-fold border-top" [attr.aria-expanded]="opened() === card.place.placeId" (click)="opened.set(opened() === card.place.placeId ? null : card.place.placeId)">
              <i class="bi bi-clock-history" aria-hidden="true"></i>
              <strong class="flex-grow-1">{{ 'Derniers changements' | translate }}</strong>
              <i class="bi" [class]="opened() === card.place.placeId ? 'bi-chevron-up' : 'bi-chevron-down'" aria-hidden="true"></i>
            </button>
            @if (opened() === card.place.placeId) { <kiwibi-mode-journal [place]="card.place.placeId" /> }
          }
        </section>
      } @empty {
        @if (!modes.failed()) { <p class="text-secondary mb-0">{{ modes.all() ? ("Aucun lieu pour l'instant." | translate) : ('Chargement…' | translate) }}</p> }
      }
      <p class="kb-hint mb-0">
        <i class="bi bi-shield-exclamation" aria-hidden="true"></i>
        <span><strong>{{ "Kiwibi n'est pas une alarme." | translate }}</strong> {{ "« Absent » prévient, sans garantie si Internet ou le courant est coupé." | translate }}</span>
      </p>
    </div>
  `,
})
export class ModesPage {
  private readonly dialogs = inject(Dialogs);
  private readonly scenes = inject(Scenes);
  private readonly toasts = inject(Toasts);
  protected readonly modes = inject(Modes);
  protected readonly busy = signal(false);
  protected readonly opened = signal<string | null>(null);
  protected readonly settle = (mode: HouseMode) => t('Régler « {{name}} »', { name: modeName(mode) });

  private readonly rulesResource = httpResource<AlertRule[]>(() => (this.modes.used().length ? '/api/alert-rules' : undefined));
  private readonly rules = latest(this.rulesResource);
  private readonly automationsResource = httpResource<Automations>(() => (this.modes.used().length ? '/api/automations' : undefined));
  private readonly automations = latest(this.automationsResource);

  protected readonly cards = computed(() => (this.modes.all() ?? []).filter((one) => one.settings).map((place) => ({
    place, rows: houseModes.map((mode) => ({ mode, detail: this.detail(place, mode.code) || t(mode.text) })),
  })));

  constructor() {
    const reloads = [reloader(this.rulesResource), reloader(this.automationsResource)];
    refreshOnChange(() => reloads.forEach((reload) => reload()));
  }

  /** « Lance « Je pars » · 2 alertes · 1 automatisme ». */
  private detail({ placeId, settings }: PlaceMode, mode: HouseMode): string {
    const { scenes, nightFrom, nightTo } = settings!;
    const scene = this.scenes.nameOf(scenes[mode] ?? '');
    const places = new Map(this.automations()?.devices.map((d) => [d.id, d.placeId]));
    const rules = (this.rules() ?? []).filter((rule) => rule.enabled && rule.modes?.includes(mode) && (rule.placeId ?? places.get(rule.deviceId ?? '')) === placeId).length;
    const scenarios = (this.automations()?.scenarios ?? []).filter((one) => one.enabled && (one.kind === 'mode'
      ? one.placeId === placeId && one.state === mode : one.modes?.includes(mode) && places.get(one.deviceId) === placeId)).length;
    return [
      mode === 'night' && nightFrom ? t('De {{from}} à {{to}}, tous les jours', { from: nightFrom, to: nightTo }) : '',
      scene ? t('Lance « {{name}} »', { name: scene }) : '',
      rules > 1 ? t('{{count}} alertes', { count: rules }) : rules ? t('1 alerte') : '',
      scenarios > 1 ? t('{{count}} automatismes', { count: scenarios }) : scenarios ? t('1 automatisme') : '',
    ].filter(Boolean).join(' · ');
  }

  protected async save(place: PlaceMode, changes: Partial<ModeSettings>, field: HTMLInputElement): Promise<void> {
    this.busy.set(true);
    try {
      await this.modes.save(place.placeId, { ...place.settings!, ...changes });
    } catch (error) {
      // Refusé : l'interrupteur redit ce qui est vrai.
      field.checked = !field.checked;
      this.toasts.failure(errorMessage(error));
    } finally {
      this.busy.set(false);
    }
  }

  protected async edit(place: PlaceMode, mode: HouseMode): Promise<void> {
    const { ModeSettingsDialog } = await import('./mode-settings-dialog');
    await this.dialogs.open(ModeSettingsDialog, { place, mode });
  }
}
