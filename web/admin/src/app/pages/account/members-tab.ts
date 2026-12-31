import { httpResource } from '@angular/common/http';
import { Component, computed, inject, input, linkedSignal } from '@angular/core';
import { dateTime } from '@kiwibi/core/format';
import { latest } from '@kiwibi/core/latest';
import { Page, roleNames } from '@kiwibi/core/models';
import { Dialogs } from '@kiwibi/shared/dialogs';
import { Pager } from '@kiwibi/shared/pager';
import { SearchBox } from '@kiwibi/shared/search-box';
import { BsDropdownModule } from 'ngx-bootstrap/dropdown';
import { MemberRow } from '../../core/models';
import { liveRequest } from '../../core/live';
import { t } from '@kiwibi/core/translation';
import { TranslatePipe } from '@ngx-translate/core';
import { AccountSupport } from './account-support';

const when = (date: string | null, none: string): string => (date ? dateTime(date) : none);

/** Les utilisateurs d'un compte, avec ce que le support peut faire pour eux. */
@Component({
  selector: 'kiwibi-members-tab',
  imports: [BsDropdownModule, Pager, SearchBox, TranslatePipe],
  template: `
    <section class="card" [attr.aria-label]="'Utilisateurs' | translate">
      <div class="card-body kb-filters"><kiwibi-search [hint]="'Nom ou adresse' | translate" [value]="filter()" (search)="search.set($event)" /></div>
      @if (list(); as found) {
        @if (rows().length) {
          <div class="table-responsive">
            <table class="table table-striped kb-table">
              <thead>
                <tr>
                  <th scope="col">{{ 'Nom' | translate }}</th>
                  <th scope="col">{{ 'Rôle' | translate }}</th>
                  <th scope="col">{{ 'Double authentification' | translate }}</th>
                  <th scope="col">{{ 'Première connexion' | translate }}</th>
                  <th scope="col">{{ 'Dernière connexion' | translate }}</th>
                  <th scope="col" class="kb-fit"><span class="visually-hidden">{{ 'Actions' | translate }}</span></th>
                </tr>
              </thead>
              <tbody>
                @for (m of rows(); track m.id) {
                  <tr>
                    <td>
                      <strong class="text-break me-2">{{ m.name }}</strong>
                      @if (m.invited) {
                        <span class="badge kb-badge">{{ 'Invitation en attente' | translate }}</span>
                      } @else if (!m.confirmed) {
                        <span class="badge kb-badge">{{ 'Adresse non confirmée' | translate }}</span>
                      }
                      <div class="small text-secondary text-break">{{ m.email }}</div>
                    </td>
                    <td class="text-nowrap" [attr.data-label]="'Rôle' | translate">{{ m.roleName }}</td>
                    <td [attr.data-label]="'Double authentification' | translate">{{ m.twoFactor ? ('Activée' | translate) : ('Désactivée' | translate) }}</td>
                    <td class="text-nowrap" [attr.data-label]="'Première connexion' | translate">{{ m.first }}</td>
                    <td class="text-nowrap" [attr.data-label]="'Dernière connexion' | translate">{{ m.last }}</td>
                    <td class="kb-fit">
                      <div dropdown container="body" placement="bottom right">
                        <button dropdownToggle type="button" class="btn btn-plain btn-icon" [attr.aria-label]="'Actions pour {{name}}' | translate: { name: m.name }"><i class="bi bi-three-dots-vertical" aria-hidden="true"></i></button>
                        <ul *dropdownMenu class="dropdown-menu dropdown-menu-end">
                          @if (m.invited) {
                            <li><button type="button" class="dropdown-item" (click)="sendLink(m, 'invitation')"><i class="bi bi-envelope me-2" aria-hidden="true"></i>{{ "Renvoyer l'invitation" | translate }}</button></li>
                          } @else {
                            <li><button type="button" class="dropdown-item" (click)="sendLink(m, 'passwordLink')"><i class="bi bi-key me-2" aria-hidden="true"></i>{{ 'Envoyer un lien de mot de passe' | translate }}</button></li>
                          }
                          @if (m.twoFactor) {
                            <li><button type="button" class="dropdown-item" (click)="disableTwoFactor(m)"><i class="bi bi-shield-x me-2" aria-hidden="true"></i>{{ 'Désactiver la double authentification' | translate }}</button></li>
                          }
                        </ul>
                      </div>
                    </td>
                  </tr>
                }
              </tbody>
            </table>
          </div>
        } @else {
          <p class="card-body text-secondary mb-0">{{ search() ? ('Aucun utilisateur ne correspond.' | translate) : ('Aucun utilisateur.' | translate) }}</p>
        }
        <kiwibi-pager [label]="'utilisateurs' | translate" [current]="found.number" [total]="found.total" [size]="found.size" (choose)="page.set($event)" />
      } @else {
        <p class="card-body text-secondary mb-0">{{ 'Chargement…' | translate }}</p>
      }
    </section>
  `,
})
export class MembersTab {
  private readonly dialogs = inject(Dialogs);
  private readonly support = inject(AccountSupport);

  readonly accountId = input.required<string>();
  /** Le filtre de départ (`?q=`), venu de la recherche globale. */
  readonly filter = input('');
  protected readonly search = linkedSignal(() => this.filter());
  protected readonly page = linkedSignal({ source: this.search, computation: () => 1 });
  protected readonly list = latest(
    httpResource<Page<MemberRow>>(liveRequest(() => ({
      url: `/api/accounts/${this.accountId()}/members`,
      params: { page: this.page(), ...(this.search() && { search: this.search() }) },
    }), () => this.accountId())),
    () => this.accountId(),
  );
  protected readonly rows = computed(() => (this.list()?.items ?? []).map((m) => ({
    ...m,
    roleName: t(roleNames[m.role]),
    first: when(m.firstSignInAt, t('Jamais')),
    last: when(m.lastSignInAt, t('Jamais')),
  })));

  protected async disableTwoFactor(member: MemberRow): Promise<void> {
    await this.support.withReason('disableTwoFactor', member, {
      heading: t('Désactiver la double authentification'), label: t('Désactiver'), password: true,
      text: t("{{name}} se connectera avec son seul mot de passe, et en sera prévenu par e-mail. Vérifiez d'abord que la demande vient bien de cette personne.", { name: member.name }),
    });
  }

  protected async sendLink(member: MemberRow, kind: 'invitation' | 'passwordLink'): Promise<void> {
    const [title, text] = kind === 'invitation'
      ? [t("Renvoyer l'invitation"), t("{{name}} reçoit un nouveau lien par e-mail ; l'ancien ne marche plus.", { name: member.name })]
      : [t('Envoyer un lien de mot de passe'), t('{{name}} reçoit par e-mail un lien pour choisir un nouveau mot de passe.', { name: member.name })];
    await this.dialogs.confirm(title, text, t('Envoyer'), () => this.support.ask(kind, member));
  }
}
