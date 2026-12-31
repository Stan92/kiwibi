import { httpResource } from '@angular/common/http';
import { Component, computed, effect, inject, input, output, untracked } from '@angular/core';
import { Router } from '@angular/router';
import { TranslatePipe } from '@ngx-translate/core';
import { Clock } from '../../core/clock';
import { ago, dateTime } from '../../core/format';
import { latest } from '../../core/latest';
import { Device } from '../../core/models';
import { Session } from '../../core/session';
import { t } from '../../core/translation';
import { Dialogs } from '../../shared/dialogs';
import { HelpDialog } from '../support/help-dialog';

/** Ce que le serveur dit d'une carte qui n'est pas en ligne : textes déjà écrits dans la langue de la page. */
export interface OfflineDiagnosis {
  cause: 'notLinked' | 'keyRefused' | 'neverConnected' | 'turnedOff' | 'notBackAfterRestart' | 'batteryEmpty' | 'powerDrop' | 'weakWifi' | 'unknown'
    | 'wifiNotFound' | 'wifiPassword' | 'noAddress' | 'serverNotFound' | 'secureLinkRefused' | 'serverUnreachable';
  name: string;
  explanation: string;
  others: string[];
  steps: string[];
  lastSeenAt: string | null;
  refused: number;
  lastRefusedAt: string | null;
  wifi: number | null;
  battery: number | null;
  /** La dernière erreur de connexion annoncée par la carte, à sa dernière connexion (SDK 0.10.0). */
  cardError: string | null;
  cardErrorCount: number | null;
  cardErrorAt: string | null;
}

/** Les causes qu'une nouvelle clé règle. */
const keyCauses: OfflineDiagnosis['cause'][] = ['notLinked', 'keyRefused', 'neverConnected'];

/** « Pourquoi hors ligne ? » : la cause la plus probable d'après ce que Kiwibi sait, et quoi faire, dans l'ordre. */
@Component({
  selector: 'kiwibi-offline-help',
  imports: [TranslatePipe],
  template: `
    @if (found(); as f) {
      <section class="card kb-offline-help" [attr.aria-label]="'Pourquoi hors ligne ?' | translate">
        <div class="card-body">
          <h2 class="h5 mb-1"><i class="bi bi-question-circle me-2" aria-hidden="true"></i>{{ 'Pourquoi hors ligne ?' | translate }}</h2>
          <p class="mb-2"><strong>{{ f.name }}</strong> — {{ f.explanation }}</p>
          <ol class="mb-2">
            @for (step of f.steps; track $index) {
              <li>{{ step }}</li>
            }
          </ol>
          @if (f.others.length) {
            <p class="small text-secondary mb-2">{{ 'Aussi vu : {{causes}}' | translate: { causes: f.others.join(', ') } }}</p>
          }
          <div class="d-flex flex-wrap align-items-center gap-3">
            @if (canLink()) {
              <button type="button" class="btn btn-primary" (click)="link.emit()">
                @if (device().linked) {
                  <i class="bi bi-key me-1" aria-hidden="true"></i>{{ 'Changer la clé' | translate }}
                } @else {
                  <i class="bi bi-link-45deg me-1" aria-hidden="true"></i>{{ 'Relier une carte' | translate }}
                }
              </button>
            }
            @if (canReplace()) {
              <button type="button" class="btn btn-plain" (click)="replace.emit()">
                <i class="bi bi-arrow-repeat me-1" aria-hidden="true"></i>{{ 'Remplacer la carte' | translate }}
              </button>
            }
            @if (session.member()) {
              <button type="button" class="btn btn-plain" (click)="writeToSupport()">
                <i class="bi bi-life-preserver me-1" aria-hidden="true"></i>{{ 'Écrire au support' | translate }}
              </button>
            }
            <details class="small">
              <summary>{{ 'Ce que Kiwibi sait' | translate }}</summary>
              <ul class="mb-0 mt-2">
                @for (fact of facts(); track $index) {
                  <li>{{ fact }}</li>
                }
              </ul>
            </details>
          </div>
        </div>
      </section>
    }
  `,
})
export class OfflineHelp {
  readonly device = input.required<Device>();
  /** Demande une nouvelle clé : la page ouvre la fenêtre « Relier une carte ». */
  readonly link = output<void>();
  /** La carte ne remarche plus : une autre prend sa place. */
  readonly replace = output<void>();

  protected readonly session = inject(Session);
  private readonly dialogs = inject(Dialogs);
  private readonly router = inject(Router);
  private readonly clock = inject(Clock);

  /**
   * L'adresse à part : l'appareil est un nouvel objet à chaque relecture de la page, l'adresse, elle, ne change pas. Sinon
   * la demande repartirait de zéro chaque fois, et l'encadré disparaîtrait un instant en faisant sauter la page.
   */
  private readonly address = computed(() => (this.device().online ? undefined : `/api/devices/${encodeURIComponent(this.device().id)}/offline`));
  private readonly diagnosis = httpResource<OfflineDiagnosis | null>(() => this.address());
  private readonly last = latest(this.diagnosis, this.address);
  protected readonly found = computed(() => (this.device().online ? null : this.last()));
  /** La liaison reste aux membres du compte qui la gèrent, jamais à une assistance. */
  protected readonly canLink = computed(() =>
    !!this.found() && keyCauses.includes(this.found()!.cause) && this.session.canManage() && this.session.member());
  /** Une carte jamais venue n'a rien à remplacer : il lui faut son code. */
  protected readonly canReplace = computed(() =>
    this.device().linked && !!this.device().lastSeenAt && this.session.canManage() && this.session.member());
  protected readonly facts = computed(() => {
    const f = this.found();
    if (!f) return [];
    const now = this.clock.now();
    return [
      f.lastSeenAt ? t('Dernier message : {{when}} ({{ago}})', { when: dateTime(f.lastSeenAt), ago: ago(f.lastSeenAt, now) }) : t('Aucun message reçu de cette carte'),
      ...(f.refused ? [t('Connexions refusées : {{count}}, la dernière {{ago}}', { count: f.refused, ago: ago(f.lastRefusedAt!, now) })] : [t('Aucune connexion refusée')]),
      ...(f.wifi !== null ? [t('Dernier signal Wi-Fi : {{dbm}} dBm', { dbm: f.wifi })] : []),
      ...(f.battery !== null ? [t('Dernière batterie : {{percent}} %', { percent: Math.round(f.battery) })] : []),
      ...(f.cardError ? [(f.cardErrorCount ?? 1) > 1
        ? t('Erreur vue par la carte {{ago}} : {{error}} ({{count}} fois)', { ago: ago(f.cardErrorAt!, now), error: f.cardError, count: f.cardErrorCount })
        : t('Erreur vue par la carte {{ago}} : {{error}}', { ago: ago(f.cardErrorAt!, now), error: f.cardError })] : []),
    ];
  });

  constructor() {
    // Relu avec l'appareil, sans effacer ce qui est affiché.
    effect(() => {
      if (!this.device().online) untracked(() => this.diagnosis.reload());
    });
  }

  /** Le formulaire du support, avec cette carte choisie et la cause annoncée dans ce qui part. */
  protected async writeToSupport(): Promise<void> {
    const dialog = await this.dialogs.open(HelpDialog, { preset: this.device().id, subject: 'connection' }, true);
    if (dialog.created) await this.router.navigate(['/support', dialog.created.id]);
  }
}
