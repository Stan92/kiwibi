import { httpResource } from '@angular/common/http';
import { Component, computed, inject, input, model, output } from '@angular/core';
import { RouterLink } from '@angular/router';
import { TranslatePipe } from '@ngx-translate/core';
import { SensorWork } from '../../core/guides';
import { refreshOnChange, reloader } from '../../core/refresh';
import { Sensor, SensorAccess, Sensors, messagesUrl } from '../../core/sensors';
import { mark } from '../../core/translation';
import { CopyField } from '../../shared/copy-field';
import { KeyAddress } from '../sensors/key-address';
import { SensorActions } from '../sensors/sensor-actions';

/**
 * Ce qu'un guide fait d'un capteur ou d'une prise du commerce : créer son accès, montrer les valeurs à recopier, lire ses
 * messages, permettre de le commander. Le mot de passe reste en mémoire le temps du guide, jamais dans le navigateur.
 */
@Component({
  selector: 'kiwibi-guide-sensor',
  imports: [CopyField, KeyAddress, RouterLink, TranslatePipe],
  host: { class: 'd-grid gap-3' },
  template: `
    @switch (work()) {
      @case ('sensor') {
        @if (access(); as given) {
          <p class="kb-hint mb-0" role="status"><i class="bi bi-check-circle" aria-hidden="true"></i><span>{{ "L'accès de « {{name}} » est créé." | translate: { name: given.name } }}</span></p>
        }
        <div>
          <button type="button" class="btn" [class]="access() ? 'btn-plain' : 'btn-primary'" (click)="create()">
            <i class="bi bi-key me-2" aria-hidden="true"></i>{{ access() ? ('En créer un autre' | translate) : ('Créer son accès' | translate) }}
          </button>
        </div>
      }
      @case ('values') {
        @if (access(); as given) {
          @if (web()) {
            <kiwibi-copy fieldId="guide-url" [label]="'Adresse' | translate" [value]="url()" />
          } @else if (joined()) {
            <kiwibi-copy fieldId="guide-host" [label]="'Serveur et port' | translate" [value]="given.host + ':' + given.port" />
          } @else {
            <kiwibi-copy fieldId="guide-host" [label]="'Serveur' | translate" [value]="given.host" />
            <kiwibi-copy fieldId="guide-port" [label]="'Port' | translate" [value]="'' + given.port" />
          }
          <kiwibi-copy fieldId="guide-user" [label]="user | translate" [value]="given.userName" />
          <kiwibi-copy fieldId="guide-password" [label]="'Mot de passe' | translate" [value]="given.password" />
          @if (web()) {
            <details>
              <summary>{{ "Il ne demande qu'une adresse ?" | translate }}</summary>
              <kiwibi-key-address class="my-2" [sensorId]="given.id" [keyed]="!!sensor()?.keyed" />
            </details>
          }
          <p class="kb-hint mb-0" role="status">
            @if (heard()) {
              <i class="bi bi-check-circle" aria-hidden="true"></i><span>{{ 'Premier message reçu' | translate }}</span>
            } @else {
              <i class="bi bi-hourglass-split" aria-hidden="true"></i><span>{{ 'Kiwibi attend son premier message…' | translate }}</span>
            }
          </p>
        } @else {
          @for (sensor of sensors.all(); track sensor.id) {
            <div class="kb-hint">
              <i class="bi bi-key" aria-hidden="true"></i>
              <span class="kb-shrink flex-grow-1">{{ "Le mot de passe de « {{name}} » n'est plus à l'écran." | translate: { name: sensor.name } }}</span>
              <button type="button" class="btn btn-plain btn-sm flex-shrink-0" (click)="renew(sensor)">{{ 'En créer un autre' | translate }}</button>
            </div>
          } @empty {
            <p class="kb-hint mb-0"><i class="bi bi-info-circle" aria-hidden="true"></i><span>{{ none | translate }}</span></p>
          }
        }
      }
      @case ('sort') {
        @for (sensor of sensors.all(); track sensor.id) {
          <div class="kb-hint" role="status">
            <i class="bi" [class]="sensor.messages ? 'bi-envelope-check' : 'bi-hourglass-split'" aria-hidden="true"></i>
            <span class="kb-shrink flex-grow-1">{{ (sensor.messages ? spoke : silent) | translate: { name: sensor.name } }}</span>
            @if (sensor.messages) {
              <button type="button" class="btn btn-primary btn-sm flex-shrink-0" (click)="qualify(sensor)">{{ 'Qualifier' | translate }}</button>
            }
          </div>
        } @empty {
          <p class="kb-hint mb-0" role="status">
            <i class="bi" [class]="access() ? 'bi-check-circle' : 'bi-info-circle'" aria-hidden="true"></i>
            <span>{{ (access() ? ready : none) | translate: { name: access()?.name } }}</span>
          </p>
        }
      }
      @case ('allow') {
        @if (sensor(); as one) {
          @if (one.commanded === false) {
            <div><button type="button" class="btn btn-primary" (click)="allow(one)">{{ 'Permettre de commander' | translate }}</button></div>
          } @else {
            <p class="kb-hint mb-0" role="status">
              <i class="bi" [class]="one.commanded ? 'bi-check-circle' : 'bi-info-circle'" aria-hidden="true"></i>
              <span>{{ (one.commanded ? allowed : unknown) | translate: { name: one.name } }}</span>
            </p>
          }
        } @else {
          <div><a class="btn btn-plain" routerLink="/devices">{{ 'Ouvrir « Appareils »' | translate }}</a></div>
        }
      }
    }
  `,
})
export class GuideSensor {
  readonly work = input.required<SensorWork>();
  /** Le serveur et le port se saisissent dans un seul champ. */
  readonly joined = input(false);
  /** Il envoie à une adresse web : ni serveur ni port. */
  readonly web = input(false);
  readonly access = model<SensorAccess | null>(null);
  /** L'accès vient d'être créé : ses valeurs sont à l'étape suivante. */
  readonly created = output<void>();

  protected readonly sensors = inject(Sensors);
  private readonly actions = inject(SensorActions);
  private readonly resource = httpResource<Sensor>(() => (this.access() ? `/api/sensors/${this.access()!.id}` : undefined));
  protected readonly sensor = computed(() => (this.resource.hasValue() ? this.resource.value() : null));
  protected readonly url = computed(() => messagesUrl(this.access()!));
  protected readonly heard = computed(() => (this.sensor()?.messages ?? 0) > 0);

  protected readonly user = mark("Nom d'utilisateur");
  protected readonly none = mark("Aucun accès n'est créé : revenez à l'étape « Créer son accès dans Kiwibi ».");
  protected readonly spoke = mark('« {{name}} » a envoyé des messages.');
  protected readonly silent = mark("« {{name}} » n'a encore rien envoyé.");
  protected readonly ready = mark('« {{name}} » est prêt.');
  protected readonly allowed = mark('« {{name}} » se commande depuis Kiwibi.');
  protected readonly unknown = mark('Kiwibi ne sait pas commander « {{name}} ».');

  constructor() {
    const again = reloader(this.resource);
    refreshOnChange(() => {
      again();
      this.sensors.reload();
    }, 1000);
  }

  protected async create(): Promise<void> {
    const access = await this.actions.create();
    if (!access) return;
    this.access.set(access);
    this.created.emit();
  }

  protected async renew(sensor: Sensor): Promise<void> {
    this.access.set((await this.actions.newPassword(sensor)) ?? this.access());
  }

  protected async qualify(sensor: Sensor): Promise<void> {
    if (await this.actions.qualify(sensor)) this.actions.settled(sensor);
  }

  protected async allow(sensor: Sensor): Promise<void> {
    if (await this.actions.command(sensor)) this.resource.reload();
  }
}
