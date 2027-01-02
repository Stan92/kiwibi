import { HttpClient } from '@angular/common/http';
import { Component, OnInit, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { TranslatePipe } from '@ngx-translate/core';
import { firstValueFrom } from 'rxjs';
import { Catalog } from '../../core/catalog';
import { Park } from '../../core/park';
import { Session } from '../../core/session';
import { Webhook, WebhookKind, WebhookSecret, WebhookSettings, webhookKinds } from '../../core/webhooks';
import { DialogBase } from '../../shared/dialog-base';
import { DialogFrame } from '../../shared/dialog-frame';

/** Ajouter ou modifier un webhook. Créé, il rend son secret, montré ensuite une seule fois. */
@Component({
  imports: [FormsModule, DialogFrame, TranslatePipe],
  template: `
    <kiwibi-dialog
      [heading]="hook ? ('Modifier un webhook' | translate) : ('Ajouter un webhook' | translate)"
      [label]="hook ? ('Enregistrer' | translate) : ('Ajouter' | translate)"
      [busy]="busy()" [error]="error()" (save)="save()" (cancel)="close()"
    >
      <label class="form-label" for="hook-name">{{ 'Nom' | translate }}</label>
      <input id="hook-name" class="form-control mb-3" maxlength="80" [(ngModel)]="name" [placeholder]="'Mon n8n, Home Assistant…' | translate" />

      <label class="form-label" for="hook-url">{{ 'Adresse à appeler' | translate }}</label>
      <input id="hook-url" class="form-control kb-code" type="url" inputmode="url" maxlength="1000" [(ngModel)]="url"
        placeholder="https://" aria-describedby="hook-url-help" />
      <div class="form-text mb-3" id="hook-url-help">
        {{ "Celle que donne votre outil. Elle doit commencer par https:// et être joignable depuis Internet." | translate }}
      </div>

      <fieldset class="mb-3">
        <legend class="form-label fs-6">{{ 'Envoyer quand' | translate }}</legend>
        @for (option of kinds; track option.kind) {
          <div class="form-check">
            <input class="form-check-input" type="checkbox" [id]="'hook-kind-' + option.kind" [checked]="chosen().has(option.kind)" (change)="toggle(option.kind)" />
            <label class="form-check-label" [for]="'hook-kind-' + option.kind">{{ option.name | translate }}</label>
          </div>
        }
      </fieldset>

      @if (chosen().has('device.event') && events().length) {
        <fieldset class="mb-3">
          <legend class="form-label fs-6">{{ 'Événements' | translate }}</legend>
          <div class="form-text mt-0 mb-1">{{ 'Aucun coché : tous.' | translate }}</div>
          @for (one of events(); track one.code) {
            <div class="form-check">
              <input class="form-check-input" type="checkbox" [id]="'hook-event-' + one.code" [checked]="codes().has(one.code)" (change)="flip(codes, one.code)" />
              <label class="form-check-label" [for]="'hook-event-' + one.code">{{ one.name }}</label>
            </div>
          }
        </fieldset>
      }

      @if (chosen().has('measure.updated')) {
        <fieldset class="mb-3">
          <legend class="form-label fs-6">{{ 'Mesures' | translate }}</legend>
          <div class="form-text mt-0 mb-1">{{ 'Aucune cochée : toutes.' | translate }}</div>
          @for (one of measures(); track one.code) {
            <div class="form-check">
              <input class="form-check-input" type="checkbox" [id]="'hook-measure-' + one.code" [checked]="signals().has(one.code)" (change)="flip(signals, one.code)" />
              <label class="form-check-label" [for]="'hook-measure-' + one.code">{{ one.name }}</label>
            </div>
          }
          <label class="form-label mt-2" for="hook-minutes">{{ 'Au plus une fois toutes les (minutes)' | translate }}</label>
          <input id="hook-minutes" class="form-control" type="number" min="1" max="1440" [(ngModel)]="minutes" aria-describedby="hook-minutes-help" />
          <div class="form-text" id="hook-minutes-help">{{ 'Par appareil et par mesure : la dernière valeur part, les autres attendent.' | translate }}</div>
        </fieldset>
      }

      <fieldset class="mb-3">
        <legend class="form-label fs-6">{{ 'Lieux suivis' | translate }}</legend>
        @if (session.isSuper()) {
          <div class="form-text mt-0 mb-1">{{ 'Aucun coché : tout le compte, lieux à venir compris.' | translate }}</div>
        } @else {
          <div class="form-text mt-0 mb-1">{{ 'Cochez au moins un lieu.' | translate }}</div>
        }
        @for (place of park.places(); track place.id) {
          <div class="form-check">
            <input class="form-check-input" type="checkbox" [id]="'hook-place-' + place.id" [checked]="places().has(place.id)" (change)="flip(places, place.id)" />
            <label class="form-check-label" [for]="'hook-place-' + place.id">{{ place.name }}</label>
          </div>
        }
      </fieldset>

      <label class="form-label" for="hook-token">{{ 'Jeton (facultatif)' | translate }}</label>
      <!-- « new-password » : avec « off », Chrome y mettrait le mot de passe de Kiwibi, qui partirait vers l'outil. -->
      <input id="hook-token" class="form-control kb-code" type="password" autocomplete="new-password" maxlength="500" [(ngModel)]="token"
        [placeholder]="hook?.hasToken ? ('Inchangé' | translate) : ''" aria-describedby="hook-token-help" />
      <div class="form-text" id="hook-token-help">
        {{ "Envoyé dans l'en-tête « Authorization: Bearer », pour les outils qui le vérifient (n8n : « Header Auth »)." | translate }}
      </div>
      @if (hook?.hasToken) {
        <div class="form-check mt-1">
          <input class="form-check-input" type="checkbox" id="hook-token-remove" [(ngModel)]="removeToken" />
          <label class="form-check-label" for="hook-token-remove">{{ 'Retirer le jeton' | translate }}</label>
        </div>
      }
    </kiwibi-dialog>
  `,
})
export class WebhookDialog extends DialogBase implements OnInit {
  hook: Webhook | null = null;
  /** Rempli à la création : le secret à montrer. */
  created: WebhookSecret | null = null;

  private readonly http = inject(HttpClient);
  private readonly catalog = inject(Catalog);
  protected readonly park = inject(Park);
  protected readonly session = inject(Session);

  protected readonly kinds = webhookKinds;
  protected readonly events = computed(() => this.catalog.all().list('event'));
  protected readonly measures = computed(() => this.catalog.all().list('measure'));

  protected name = '';
  protected url = '';
  protected minutes = 5;
  protected token = '';
  protected removeToken = false;
  protected readonly chosen = signal(new Set<WebhookKind>(['alert.opened']));
  protected readonly places = signal(new Set<string>());
  protected readonly codes = signal(new Set<string>());
  protected readonly signals = signal(new Set<string>());

  ngOnInit(): void {
    const hook = this.hook;
    if (!hook) return;
    this.name = hook.name;
    this.url = hook.url;
    this.minutes = hook.measureMinutes;
    this.chosen.set(new Set(hook.kinds));
    this.places.set(new Set(hook.placeIds));
    this.codes.set(new Set(hook.eventCodes));
    this.signals.set(new Set(hook.signals));
  }

  protected toggle(kind: WebhookKind): void {
    this.flip(this.chosen, kind);
  }

  protected flip<T>(set: ReturnType<typeof signal<Set<T>>>, value: T): void {
    set.update((old) => {
      const next = new Set(old);
      if (!next.delete(value)) next.add(value);
      return next;
    });
  }

  protected save(): Promise<void> {
    return this.run(async () => {
      const body: WebhookSettings = {
        name: this.name, url: this.url.trim(), kinds: [...this.chosen()], placeIds: [...this.places()],
        deviceIds: this.hook?.deviceIds ?? [], eventCodes: [...this.codes()], signals: [...this.signals()],
        measureMinutes: this.minutes,
        token: this.removeToken ? '' : this.token.trim() || (this.hook ? null : ''),
      };
      if (this.hook) await firstValueFrom(this.http.put(`/api/webhooks/${this.hook.id}`, body));
      else this.created = await firstValueFrom(this.http.post<WebhookSecret>('/api/webhooks', body));
    });
  }
}
