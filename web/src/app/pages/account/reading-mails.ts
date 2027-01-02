import { HttpClient, httpResource } from '@angular/common/http';
import { Component, computed, effect, inject, signal } from '@angular/core';
import { TranslatePipe } from '@ngx-translate/core';
import { firstValueFrom } from 'rxjs';
import { PageError } from '../../core/errors';
import { dateFormat } from '../../core/locale';
import { Options } from '../../core/options';
import { localZone } from '../../core/schedules';
import { mark, t } from '../../core/translation';
import { DeviceAdd } from '../../shared/device-add';
import { Pick } from '../../shared/pick';
import { Outcome, Sending } from './sending';

type Rhythm = 'daily' | 'weekly' | 'monthly';

export interface ReadingMails {
  rhythms: Rhythm[];
  format: 'excel' | 'csv';
  /** Null : tous ceux que la personne voit. */
  devices: { id: string; name: string }[] | null;
  nextAt: string | null;
}

/** Les mesures envoyées chaque jour, semaine ou mois à la personne connectée. Rien n'est coché au départ. */
@Component({
  selector: 'kiwibi-reading-mails',
  imports: [DeviceAdd, Outcome, Pick, TranslatePipe],
  host: { class: 'card', role: 'region', 'aria-labelledby': 'readings-title' },
  template: `
    <div class="card-header kb-head"><h2 class="h3 mb-0" id="readings-title">{{ 'Mes mesures par e-mail' | translate }}</h2></div>
    <form class="card-body pt-0" (submit)="$event.preventDefault(); save()">
      <p>{{ "Un e-mail avec l'essentiel de vos mesures, et le fichier complet en pièce jointe." | translate }}</p>
      @if (resource.error()) {
        <p role="alert">
          {{ "Votre choix n'a pas pu être lu." | translate }}
          <button type="button" class="btn btn-link p-0 align-baseline" (click)="resource.reload()">{{ 'Réessayer' | translate }}</button>
        </p>
      }
      @if (!options.mail()) {
        <p class="small text-secondary">{{ "L'envoi d'e-mails n'est pas réglé sur ce serveur : rien ne partira." | translate }}</p>
      }
      <!-- Tant que le choix n'est pas arrivé, rien ne se saisit : il effacerait ce qui vient d'être choisi. -->
      <fieldset class="d-grid gap-3" [disabled]="!resource.hasValue()">
        <div role="group" aria-labelledby="readings-when">
          <div class="form-label" id="readings-when">{{ 'Les recevoir' | translate }}</div>
          <ul class="kb-export-list">
            @for (one of all; track one.key) {
              <li><label>
                <span><strong>{{ one.name | translate }}</strong><span class="small text-secondary">{{ one.about | translate }}</span></span>
                <input type="checkbox" class="form-check-input" [checked]="rhythms().has(one.key)" (change)="toggle(one.key)" />
              </label></li>
            }
          </ul>
        </div>
        @if (rhythms().size) {
          <div>
            <kiwibi-pick [label]="'Les appareils' | translate" [choices]="scopes()" [(value)]="scope" />
            @if (scope() === 'some') {
              @if (devices().length) {
                <ul class="kb-export-list mt-2">
                  @for (one of devices(); track one.id) {
                    <li><div>
                      <strong>{{ one.name }}</strong>
                      <button type="button" class="btn-close" [attr.aria-label]="'Retirer {{name}}' | translate: { name: one.name }" (click)="remove(one.id)"></button>
                    </div></li>
                  }
                </ul>
              }
              @if (devices().length < 50) { <kiwibi-device-add [taken]="taken()" [label]="'Ajouter un appareil' | translate" (add)="add($event)" /> }
            }
          </div>
          <div>
            <kiwibi-pick [label]="'Le fichier' | translate" [choices]="formats()" [(value)]="format" />
            @if (format() === 'csv') { <p class="form-text mb-0">{{ 'Pour un autre logiciel : une archive ZIP de deux fichiers.' | translate }}</p> }
          </div>
          @if (next(); as date) {
            <p class="form-text m-0">{{ 'Prochain : {{date}}.' | translate: { date } }}</p>
          }
        }
        <kiwibi-outcome [error]="sending.error()" [done]="sending.done()" />
        <div class="d-flex flex-wrap gap-2">
          <button type="submit" class="btn btn-primary" [disabled]="sending.busy()">{{ 'Enregistrer' | translate }}</button>
          @if (options.mail()) {
            <button type="button" class="btn btn-plain" [disabled]="sending.busy()" (click)="sample()">{{ "M'envoyer celles d'hier" | translate }}</button>
          }
        </div>
      </fieldset>
    </form>
  `,
})
export class ReadingMailsCard {
  private readonly http = inject(HttpClient);
  protected readonly options = inject(Options);
  protected readonly resource = httpResource<ReadingMails>(() => '/api/me/readings');
  protected readonly sending = new Sending();

  protected readonly all: readonly { key: Rhythm; name: string; about: string }[] = [
    { key: 'daily', name: mark('Chaque jour'), about: mark('Le matin, toutes les mesures de la veille.') },
    { key: 'weekly', name: mark('Chaque semaine'), about: mark('Le lundi matin, une ligne par heure.') },
    { key: 'monthly', name: mark('Chaque mois'), about: mark('Le premier du mois, une ligne par heure.') },
  ];
  protected readonly scopes = computed(() => [{ key: 'all' as const, name: t('Tous mes appareils') }, { key: 'some' as const, name: t('Ceux que je choisis') }]);
  protected readonly formats = computed(() => [{ key: 'excel' as const, name: 'Excel' }, { key: 'csv' as const, name: 'CSV' }]);

  protected readonly rhythms = signal<ReadonlySet<Rhythm>>(new Set());
  protected readonly scope = signal<'all' | 'some' | null>('all');
  protected readonly devices = signal<{ id: string; name: string }[]>([]);
  protected readonly format = signal<'excel' | 'csv' | null>('excel');
  protected readonly taken = computed(() => this.devices().map((d) => d.id));
  private readonly moment = dateFormat({ weekday: 'long', day: 'numeric', month: 'long', hour: '2-digit', minute: '2-digit' });
  /** Le prochain envoi de ce qui est enregistré. */
  protected readonly next = computed(() => {
    const at = this.resource.hasValue() ? this.resource.value().nextAt : null;
    return at ? this.moment().format(new Date(at)) : null;
  });

  constructor() {
    effect(() => {
      if (!this.resource.hasValue()) return;
      const { rhythms, format, devices } = this.resource.value();
      this.rhythms.set(new Set(rhythms));
      this.format.set(format);
      this.scope.set(devices ? 'some' : 'all');
      this.devices.set(devices ?? []);
    });
  }

  protected toggle(rhythm: Rhythm): void {
    this.rhythms.update((all) => {
      const next = new Set(all);
      if (!next.delete(rhythm)) next.add(rhythm);
      return next;
    });
  }

  protected add(device: { id: string; name: string }): void {
    this.devices.update((all) => [...all, device]);
  }

  protected remove(id: string): void {
    this.devices.update((all) => all.filter((d) => d.id !== id));
  }

  protected save(): Promise<void> {
    return this.sending.run(async () => {
      const chosen = this.scope() === 'some';
      if (this.rhythms().size && chosen && !this.devices().length) throw new PageError(t('Ajoutez au moins un appareil.'));
      await firstValueFrom(this.http.put('/api/me/readings', {
        rhythms: [...this.rhythms()], format: this.format(), devices: chosen ? this.taken() : null, timeZone: localZone(),
      }));
      this.resource.reload();
    }, t('Choix enregistré.'));
  }

  /** Avec les choix enregistrés, pas ceux en cours de saisie. */
  protected sample(): Promise<void> {
    return this.sending.run(
      () => firstValueFrom(this.http.post('/api/me/readings/sample', { timeZone: localZone() })),
      t('E-mail envoyé à votre adresse, avec les choix enregistrés.'),
    );
  }
}
