import { HttpClient, httpResource } from '@angular/common/http';
import { Component, computed, inject } from '@angular/core';
import { firstValueFrom } from 'rxjs';
import { Clock } from '../../core/clock';
import { ago, dateTime } from '../../core/format';
import { latest } from '../../core/latest';
import { localPages } from '../../core/local-pages';
import { Session } from '../../core/session';
import { Confirm } from '../../shared/confirm';
import { CopyField } from '../../shared/copy-field';
import { Dialogs } from '../../shared/dialogs';
import { Pager } from '../../shared/pager';
import { Outcome, Sending } from './sending';
import { t } from '../../core/translation';
import { TranslatePipe } from '@ngx-translate/core';

interface Apps {
  /** Null : ce serveur n'a pas d'adresse publique, rien ne peut être relié. */
  address: string | null;
  allowed: boolean;
  apps: { id: string; name: string; linkedAt: string; lastUsedAt: string }[];
}

/** Les applications d'IA extérieures, comme Claude, qui peuvent lire Kiwibi avec l'accord de la personne. */
@Component({
  selector: 'kiwibi-linked-apps',
  imports: [CopyField, Outcome, Pager, TranslatePipe],
  // Sans boîte à elle : rien à relier, rien ne doit laisser un vide dans la page.
  host: { style: 'display: contents' },
  template: `
    @if (state(); as s) {
      @if (s.address) {
        <section class="card" aria-labelledby="linked-apps-title">
          <div class="card-header kb-head"><h2 class="h3 mb-0" id="linked-apps-title">{{ 'Applications reliées' | translate }}</h2></div>
          <div class="card-body pt-0">
            <p>{{ "Interrogez vos appareils depuis Claude, sans confier de clé à Kiwibi. L'application lit ce que vous voyez, avec vos droits ; elle ne peut rien modifier ni commander." | translate }}</p>
            @if (s.allowed) {
              @for (app of pages.rows(); track app.id) {
                <div class="d-flex align-items-center gap-2 mb-3">
                  <div class="kb-shrink">
                    <strong>{{ app.name }}</strong>
                    <div class="small text-secondary">{{ 'Reliée le {{since}}, utilisée {{used}}' | translate: { since: app.since, used: app.used } }}</div>
                  </div>
                  <button type="button" class="btn btn-plain ms-auto" [attr.aria-label]="removeLabel(app.name)" (click)="remove(app.id, app.name)">{{ 'Retirer' | translate }}</button>
                </div>
              } @empty {
                <p><span class="kb-state off">{{ 'Aucune application' | translate }}</span></p>
              }
              @if (pages.total() > pages.size) {
                <kiwibi-pager [label]="'applications' | translate" [current]="pages.page()" [total]="pages.total()" [size]="pages.size" (choose)="pages.choose($event)" />
              }
              <kiwibi-copy fieldId="app-address" [label]="'Adresse à donner à Claude' | translate" [value]="s.address" />
              <p class="form-text">{{ 'Dans Claude, sur le web : « Connecteurs », puis « Ajouter un connecteur personnalisé ». Kiwibi vous demandera votre accord.' | translate }}</p>
            } @else {
              <p><span class="kb-state off">{{ 'Fermées pour ce compte' | translate }}</span></p>
              @if (!session.isSuper()) {
                <p class="mb-0">{{ 'Le super administrateur du compte peut les ouvrir.' | translate }}</p>
              }
            }
            @if (session.isSuper()) {
              @if (!s.allowed) {
                <p>{{ "Si vous les ouvrez, chaque utilisateur du compte pourra relier la sienne. Ce qu'elle lit part alors vers le service que cette personne a choisi." | translate }}</p>
              }
              <kiwibi-outcome [error]="sending.error()" [done]="s.allowed ? sending.done() : null" />
              <button type="button" class="btn" [class]="s.allowed ? 'btn-plain' : 'btn-primary'" [disabled]="sending.busy()" (click)="s.allowed ? close() : open()">
                @if (s.allowed) { {{ 'Fermer pour tout le compte' | translate }} } @else { {{ 'Ouvrir aux utilisateurs du compte' | translate }} }
              </button>
            }
          </div>
        </section>
      }
    }
  `,
})
export class LinkedApps {
  private readonly http = inject(HttpClient);
  private readonly dialogs = inject(Dialogs);
  private readonly clock = inject(Clock);
  protected readonly session = inject(Session);

  private readonly resource = httpResource<Apps>(() => '/api/apps');
  protected readonly state = latest(this.resource);
  protected readonly sending = new Sending();
  protected readonly rows = computed(() =>
    (this.state()?.apps ?? []).map((app) => ({ ...app, since: dateTime(app.linkedAt), used: ago(app.lastUsedAt, this.clock.now()) })),
  );
  protected readonly pages = localPages(this.rows);

  protected open(): Promise<unknown> {
    return this.sending.run(() => this.allow(true), t('Chaque utilisateur du compte peut relier la sienne.'));
  }

  protected async close(): Promise<void> {
    await this.dialogs.open(Confirm, {
      title: t('Fermer les applications extérieures'), label: t('Fermer'),
      text: t('Celles que les utilisateurs de ce compte ont reliées perdent leur accès tout de suite. Il faudra les relier de nouveau.'),
      action: () => this.allow(false),
    });
  }

  protected removeLabel(name: string): string {
    return t('Retirer {{name}}', { name });
  }

  protected async remove(id: string, name: string): Promise<void> {
    await this.dialogs.open(Confirm, {
      title: this.removeLabel(name), label: t('Retirer'), text: t('{{name}} ne pourra plus lire vos appareils. Vos conversations là-bas ne changent pas.', { name }),
      action: async () => {
        await firstValueFrom(this.http.delete(`/api/me/sessions/${id}`));
        this.resource.reload();
      },
    });
  }

  private async allow(allowed: boolean): Promise<void> {
    await firstValueFrom(this.http.put('/api/apps', { allowed }));
    this.resource.reload();
  }
}
