import { HttpClient, httpResource } from '@angular/common/http';
import { Component, computed, effect, inject, signal } from '@angular/core';
import { NonNullableFormBuilder, ReactiveFormsModule } from '@angular/forms';
import { TranslatePipe } from '@ngx-translate/core';
import { firstValueFrom } from 'rxjs';
import { dateTime } from '../../core/format';
import { latest } from '../../core/latest';
import { Page } from '../../core/models';
import { mark, t } from '../../core/translation';
import { Dialogs } from '../../shared/dialogs';
import { Pager } from '../../shared/pager';
import { PasswordDialog } from '../../shared/password-dialog';
import { Outcome, Sending } from './sending';

interface Grant {
  id: string;
  openedAt: string;
  endsAt: string;
  reason: string | null;
  photos: boolean;
  changes: boolean;
}

type EventKind = 'opened' | 'extended' | 'changed' | 'closed' | 'ended' | 'asked' | 'sessionOpened' | 'viewed' | 'modified';

interface GrantEvent {
  at: string;
  kind: EventKind;
  by: string | null;
  subject: string | null;
}

/** Les durées que le serveur accepte, en heures. */
const durations = [
  { hours: 1, name: mark('Une heure') },
  { hours: 24, name: mark('Un jour') },
  { hours: 168, name: mark('Une semaine') },
] as const;

const kindNames: Record<EventKind, string> = {
  opened: mark('Accès ouvert'),
  extended: mark('Durée changée'),
  changed: mark('Droits changés'),
  closed: mark('Accès fermé'),
  ended: mark('Accès arrivé à son terme'),
  asked: mark('Accès demandé'),
  sessionOpened: mark('Entrée dans le compte'),
  viewed: mark('Appareil consulté'),
  modified: mark('Modification'),
};

/**
 * L'accès d'assistance : le super administrateur laisse l'équipe Kiwibi voir son compte, pour une durée choisie,
 * et voit ce qu'elle y a fait.
 */
@Component({
  selector: 'kiwibi-assistance',
  imports: [Outcome, Pager, ReactiveFormsModule, TranslatePipe],
  host: { style: 'display: contents' },
  template: `
    <section class="card" aria-labelledby="assistance-title">
      <div class="card-header kb-head"><h2 class="h3 mb-0" id="assistance-title">{{ "Accès de l'équipe Kiwibi" | translate }}</h2></div>
      <div class="card-body pt-0">
        <p>{{ "Pour qu'un membre de l'équipe Kiwibi vous aide, ouvrez-lui votre compte pour une durée limitée. Il ne voit jamais les utilisateurs, les connexions ni « Mon compte » ; tout ce qu'il consulte ou modifie est noté ci-dessous." | translate }}</p>
        @if (loaded()) {
          @if (grant(); as g) {
            <p>
              <span class="kb-state">{{ 'Ouvert' | translate }}</span>
              {{ "Jusqu'au {{date}}" | translate: { date: endsAt() } }}
            </p>
            @if (g.reason) {
              <p class="text-secondary">{{ 'Motif : {{reason}}' | translate: { reason: g.reason } }}</p>
            }
          } @else {
            <p><span class="kb-state off">{{ 'Fermé' | translate }}</span></p>
          }

          <div [formGroup]="form">
            <label class="form-label" for="assistance-hours">@if (grant()) { {{ 'Prolonger' | translate }} } @else { {{ 'Durée' | translate }} }</label>
            <select id="assistance-hours" class="form-select mb-3" formControlName="hours">
              @if (grant()) {
                <option [ngValue]="0">{{ 'Sans prolonger' | translate }}</option>
              }
              @for (d of durations; track d.hours) {
                <option [ngValue]="d.hours">{{ d.name | translate }}</option>
              }
            </select>
            @if (!grant()) {
              <label class="form-label" for="assistance-reason">{{ 'Motif (facultatif)' | translate }}</label>
              <input id="assistance-reason" class="form-control mb-3" formControlName="reason" maxlength="200" />
            }
            <div class="form-check">
              <input id="assistance-changes" type="checkbox" class="form-check-input" formControlName="changes" />
              <label class="form-check-label" for="assistance-changes">{{ "L'équipe peut aussi modifier le compte" | translate }}</label>
              <div class="form-text">{{ "Commandes, réglages des appareils et des lieux, règles d'alerte et automatismes. Jamais « Éteindre », ni supprimer ou délier un appareil." | translate }}</div>
            </div>
            <div class="form-check mt-2 mb-3">
              <input id="assistance-photos" type="checkbox" class="form-check-input" formControlName="photos" />
              <label class="form-check-label" for="assistance-photos">{{ "L'équipe peut voir les photos" | translate }}</label>
            </div>
          </div>

          <kiwibi-outcome [error]="sending.error()" [done]="sending.done()" />
          <div class="d-flex flex-wrap gap-2">
            @if (grant()) {
              <button type="button" class="btn btn-primary" [disabled]="sending.busy()" (click)="change()">{{ 'Enregistrer' | translate }}</button>
              <button type="button" class="btn btn-danger" [disabled]="sending.busy()" (click)="close()">{{ "Fermer l'accès" | translate }}</button>
            } @else {
              <button type="button" class="btn btn-primary" [disabled]="sending.busy()" (click)="open()">{{ 'Ouvrir un accès' | translate }}</button>
            }
          </div>
        } @else {
          <p class="text-secondary mb-0">@if (state.error()) { {{ "L'état n'a pas pu être lu." | translate }} } @else { {{ 'Chargement…' | translate }} }</p>
        }

        <h3 class="h5 mt-4">{{ 'Historique' | translate }}</h3>
        @if (history(); as found) {
          <ul class="list-unstyled mb-0">
            @for (e of found.items; track $index) {
              <li class="mb-2">
                <strong>{{ kindNames[e.kind] | translate }}</strong>
                @if (e.subject) { · {{ e.subject }} }
                <div class="small text-secondary">
                  {{ date(e.at) }}
                  @if (e.by) { · {{ e.by }} }
                </div>
              </li>
            } @empty {
              <li><span class="kb-state off">{{ "Rien pour l'instant" | translate }}</span></li>
            }
          </ul>
          @if (found.total > found.size) {
            <kiwibi-pager [label]="'événements' | translate" [current]="found.number" [total]="found.total" [size]="found.size" (choose)="page.set($event)" />
          }
        }
      </div>
    </section>
  `,
})
export class Assistance {
  private readonly http = inject(HttpClient);
  private readonly dialogs = inject(Dialogs);

  protected readonly durations = durations;
  protected readonly kindNames = kindNames;
  protected readonly sending = new Sending();
  protected readonly form = inject(NonNullableFormBuilder).group({ hours: 24, reason: '', changes: false, photos: false });

  /** 204 sans accès ouvert : la ressource vaut alors null. */
  protected readonly state = httpResource<Grant | null>(() => '/api/me/assistance');
  protected readonly loaded = computed(() => this.state.hasValue());
  protected readonly grant = computed(() => (this.state.hasValue() ? this.state.value() : null));
  protected readonly endsAt = computed(() => dateTime(this.grant()?.endsAt ?? new Date().toISOString()));

  protected readonly page = signal(1);
  private readonly events = httpResource<Page<GrantEvent>>(() => ({ url: '/api/me/assistance/events', params: { page: this.page() } }));
  protected readonly history = latest(this.events);

  constructor() {
    // Le formulaire reprend les droits de l'accès ouvert ; sans accès, les valeurs d'un nouvel accès.
    effect(() => {
      const g = this.grant();
      this.form.reset(g ? { hours: 0, reason: '', changes: g.changes, photos: g.photos } : { hours: 24, reason: '', changes: false, photos: false });
    });
  }

  protected date(at: string): string {
    return dateTime(at);
  }

  protected async open(): Promise<void> {
    const { hours, reason, changes, photos } = this.form.getRawValue();
    const dialog = await this.dialogs.open(PasswordDialog, {
      heading: t('Ouvrir un accès'), label: t('Ouvrir'),
      text: t("L'équipe Kiwibi pourra voir vos lieux, vos appareils et leur historique jusqu'à la fin de l'accès. Vous pourrez le fermer à tout moment."),
      action: (password) => firstValueFrom(this.http.post('/api/me/assistance', { hours, reason: reason.trim() || null, changes, photos, password })),
    });
    if (dialog.done) this.refresh(t('Accès ouvert.'));
  }

  protected async change(): Promise<void> {
    const g = this.grant();
    if (!g) return;
    const { hours, changes, photos } = this.form.getRawValue();
    const body = { hours: hours || null, changes, photos };
    // Donner plus demande le mot de passe ; retirer un droit, non.
    const more = !!hours || (changes && !g.changes) || (photos && !g.photos);
    if (!more) {
      await this.sending.run(() => firstValueFrom(this.http.put('/api/me/assistance', { ...body, password: null })), t('Modifications enregistrées.'));
      this.reload();
      return;
    }
    const dialog = await this.dialogs.open(PasswordDialog, {
      heading: t("Changer l'accès"), label: t('Enregistrer'),
      text: t("Vous donnez plus à l'équipe Kiwibi : confirmez avec votre mot de passe."),
      action: (password) => firstValueFrom(this.http.put('/api/me/assistance', { ...body, password })),
    });
    if (dialog.done) this.refresh(t('Modifications enregistrées.'));
  }

  protected async close(): Promise<void> {
    const done = await this.dialogs.confirm(
      t("Fermer l'accès"), t("L'équipe Kiwibi n'aura plus accès à votre compte, tout de suite."), t("Fermer l'accès"),
      () => firstValueFrom(this.http.post('/api/me/assistance/close', null)),
    );
    if (done) this.refresh(t('Accès fermé.'));
  }

  private refresh(message: string): void {
    this.sending.done.set(message);
    this.sending.error.set(null);
    this.reload();
  }

  private reload(): void {
    this.state.reload();
    this.events.reload();
  }
}
