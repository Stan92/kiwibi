import { HttpClient, httpResource } from '@angular/common/http';
import { Component, computed, inject } from '@angular/core';
import { TranslatePipe } from '@ngx-translate/core';
import { firstValueFrom } from 'rxjs';
import { Clock } from '../../core/clock';
import { errorMessage } from '../../core/errors';
import { ago } from '../../core/format';
import { latest } from '../../core/latest';
import { Park } from '../../core/park';
import { Pass, PassLink, periodText } from '../../core/passes';
import { t } from '../../core/translation';
import { Dialogs } from '../../shared/dialogs';
import { EmptyState } from '../../shared/empty-state';
import { GivePassDialog, PassLinkDialog } from './pass-dialogs';

/** Les accès de passage : quelques boutons confiés quelques jours à quelqu'un qui n'a pas de compte. */
@Component({
  selector: 'kiwibi-pass-list',
  imports: [EmptyState, TranslatePipe],
  template: `
    @if (problem(); as message) {
      <div class="kb-alert" role="alert">
        <i class="bi bi-exclamation-triangle" aria-hidden="true"></i>
        <span class="flex-grow-1">{{ message }}</span>
        <button type="button" class="btn btn-plain" (click)="passes.reload()">{{ 'Réessayer' | translate }}</button>
      </div>
    }
    <section class="card" aria-labelledby="passes-title">
      <div class="card-header kb-head">
        <h2 class="h3 mb-0" id="passes-title">{{ 'Accès de passage' | translate }}</h2>
        @if (running().length) {
          <button type="button" class="btn btn-primary" (click)="give()"><i class="bi bi-plus-lg me-1" aria-hidden="true"></i>{{ 'Donner un accès' | translate }}</button>
        }
      </div>
      @if (running().length) {
        <p class="card-body pt-0 mb-0 text-secondary">{{ 'Pour un voisin ou un artisan : quelques boutons, quelques jours, sans compte à créer.' | translate }}</p>
        <ul class="kb-passes">
          @for (row of running(); track row.pass.id) {
            <li [attr.aria-label]="row.pass.name">
              <span class="kb-kind {{ row.pass.linked ? 'switch' : 'other' }}" aria-hidden="true"><i class="bi" [class]="row.pass.linked ? 'bi-person-walking' : 'bi-hourglass-split'"></i></span>
              <div class="words">
                <strong class="text-break">{{ row.pass.name }}</strong>
                <div class="text-break">{{ row.what }}</div>
                <small>{{ row.period }}</small>
                <small>{{ row.seen }}</small>
              </div>
              <div class="buttons">
                <button type="button" class="btn btn-plain" [attr.aria-label]="linkLabel(row.pass.name)" (click)="renew(row.pass)">{{ 'Refaire le lien' | translate }}</button>
                <button type="button" class="btn btn-plain" [attr.aria-label]="endLabel(row.pass.name)" (click)="withdraw(row.pass)">{{ 'Retirer' | translate }}</button>
              </div>
            </li>
          }
        </ul>
      } @else if (list()) {
        <kiwibi-empty
          icon="bi-person-walking" [heading]="'Personne en ce moment' | translate"
          [text]="'Un voisin arrose la serre, un artisan allume le chauffage : confiez-leur quelques boutons, pour quelques jours, sans compte à créer.' | translate"
        >
          @if (park.places()?.length) {
            <button type="button" class="btn btn-primary" (click)="give()"><i class="bi bi-plus-lg me-1" aria-hidden="true"></i>{{ 'Donner un accès' | translate }}</button>
          }
        </kiwibi-empty>
      } @else if (passes.isLoading()) {
        <p class="card-body text-secondary mb-0">{{ 'Chargement…' | translate }}</p>
      }
    </section>
    @if (over().length) {
      <section class="card" aria-labelledby="passes-over">
        <div class="card-header kb-head"><h2 class="h3 mb-0" id="passes-over">{{ 'Terminés' | translate }}</h2></div>
        <ul class="kb-passes">
          @for (row of over(); track row.pass.id) {
            <li [attr.aria-label]="row.pass.name">
              <span class="kb-kind other" aria-hidden="true"><i class="bi bi-check2"></i></span>
              <div class="words"><strong class="text-break">{{ row.pass.name }}</strong><small>{{ row.period }}</small><small>{{ row.sent }}</small></div>
            </li>
          }
        </ul>
      </section>
    }
  `,
})
export class PassList {
  private readonly http = inject(HttpClient);
  private readonly dialogs = inject(Dialogs);
  private readonly clock = inject(Clock);
  protected readonly park = inject(Park);

  protected readonly passes = httpResource<Pass[]>(() => '/api/passes');
  protected readonly list = latest(this.passes);
  protected readonly problem = computed(() => {
    const error = this.passes.error();
    return error ? errorMessage(error) : null;
  });
  private readonly rows = computed(() => (this.list() ?? []).map((pass) => ({
    pass, period: periodText(pass), what: [pass.placeName, ...pass.things].filter(Boolean).join(' · '),
    seen: !pass.linked ? t('Pas encore ouvert') : t('Vu {{when}}', { when: ago(pass.lastSeenAt, this.clock.now()) }) + (pass.commands ? ` · ${this.count(pass.commands)}` : ''),
    sent: pass.linked ? this.count(pass.commands) : t('Jamais ouvert'),
  })));
  protected readonly running = computed(() => this.rows().filter((row) => row.pass.phase !== 'ended'));
  protected readonly over = computed(() => this.rows().filter((row) => row.pass.phase === 'ended'));

  protected readonly linkLabel = (name: string) => t('Refaire le lien de {{name}}', { name });
  protected readonly endLabel = (name: string) => t("Retirer l'accès de {{name}}", { name });

  private count(commands: number): string {
    return commands === 0 ? t('aucune commande') : commands === 1 ? t('1 commande') : t('{{count}} commandes', { count: commands });
  }

  protected async give(): Promise<void> {
    const dialog = await this.dialogs.open(GivePassDialog, {});
    if (!dialog.link) return;
    this.passes.reload();
    await this.dialogs.open(PassLinkDialog, { name: dialog.name().trim(), link: dialog.link });
  }

  protected async renew(pass: Pass): Promise<void> {
    let link: PassLink | null = null;
    await this.dialogs.confirm(
      t('Refaire le lien'),
      pass.linked ? t('Le téléphone déjà relié sera coupé quand un autre ouvrira le nouveau lien.') : t('Le lien déjà donné à {{name}} ne marchera plus.', { name: pass.name }),
      t('Créer un nouveau lien'),
      async () => { link = await firstValueFrom(this.http.post<PassLink>(`/api/passes/${pass.id}/link`, null)); });
    if (link) await this.dialogs.open(PassLinkDialog, { name: pass.name, link });
  }

  protected async withdraw(pass: Pass): Promise<void> {
    const done = await this.dialogs.confirm(
      t("Retirer l'accès"), t('{{name}} ne pourra plus rien voir ni commander, tout de suite.', { name: pass.name }), t('Retirer'),
      () => firstValueFrom(this.http.delete(`/api/passes/${pass.id}`)));
    if (done) this.passes.reload();
  }
}
