import { NgTemplateOutlet } from '@angular/common';
import { HttpClient, httpResource } from '@angular/common/http';
import { Component, computed, inject, input, linkedSignal, signal } from '@angular/core';
import { Router } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import { errorMessage } from '../../core/errors';
import { latest } from '../../core/latest';
import { InvitationLink, Page, User, roleNames } from '../../core/models';
import { Park } from '../../core/park';
import { Session } from '../../core/session';
import { Band } from '../../shared/band';
import { Dialogs } from '../../shared/dialogs';
import { Face } from '../../shared/face';
import { MenuAction, MoreMenu } from '../../shared/more-menu';
import { Pager } from '../../shared/pager';
import { SearchBox } from '../../shared/search-box';
import { Tab, TabBar } from '../../shared/tab-bar';
import { PassList } from './pass-list';
import { InvitationDialog, UserDialog } from './user-dialogs';
import { t } from '../../core/translation';
import { TranslatePipe } from '@ngx-translate/core';

@Component({
  imports: [Band, MoreMenu, NgTemplateOutlet, Face, Pager, PassList, SearchBox, TabBar, TranslatePipe],
  templateUrl: './users.html',
})
export class Users {
  private readonly http = inject(HttpClient);
  private readonly dialogs = inject(Dialogs);
  protected readonly park = inject(Park);
  protected readonly session = inject(Session);
  protected readonly roleNames = roleNames;
  private readonly router = inject(Router);

  /** La rubrique ouverte (« ?tab=passes »). */
  readonly tab = input<string>();
  protected readonly tabs = computed<readonly Tab[]>(() => [
    { code: 'users', name: t('Utilisateurs'), icon: 'bi-people' }, { code: 'passes', name: t('Accès de passage'), icon: 'bi-person-walking' },
  ]);
  protected readonly active = computed(() => (this.tab() === 'passes' ? 'passes' : 'users'));

  protected open(tab: string): void {
    void this.router.navigate([], { queryParams: { tab: tab === 'users' ? null : tab }, queryParamsHandling: 'merge', replaceUrl: true });
  }

  protected readonly search = signal('');
  /** Une nouvelle recherche ramène à la première page. */
  protected readonly page = linkedSignal({ source: this.search, computation: () => 1 });
  protected readonly users = httpResource<Page<User>>(() => ({
    url: '/api/users',
    params: { page: this.page(), ...(this.search() && { search: this.search() }) },
  }));
  protected readonly list = latest(this.users);
  protected readonly rows = computed(() =>
    (this.list()?.items ?? []).map((user) => ({
      user,
      places: user.places.map((id) => this.park.placeName(id)).filter(Boolean)
        .sort((a, b) => a.localeCompare(b, 'fr')).join(', '),
    })),
  );
  protected readonly problem = computed(() => {
    const error = this.users.error();
    return error ? errorMessage(error) : null;
  });

  protected readonly more = (name: string) => t('Autres actions pour {{name}}', { name });

  protected actionsFor(user: User): MenuAction[] {
    const name = user.displayName;
    return [
      { icon: 'bi-pencil', name: t('Modifier'), label: t('Modifier {{name}}', { name }), run: () => this.edit(user) },
      ...(user.invited ? [{ icon: 'bi-link-45deg', name: t("Nouveau lien d'invitation"), label: t("Nouveau lien d'invitation pour {{name}}", { name }), run: () => this.invite(user) }] : []),
      ...(user.canDelete ? [{ icon: 'bi-trash', name: t('Supprimer'), label: t('Supprimer {{name}}', { name }), danger: true, run: () => this.remove(user) }] : []),
    ];
  }

  protected async edit(user: User | null): Promise<void> {
    const dialog = await this.dialogs.open(UserDialog, { user });
    if (!dialog.done) return;
    this.users.reload();
    if (dialog.invitation) await this.dialogs.open(InvitationDialog, { invitation: dialog.invitation });
  }

  protected async invite(user: User): Promise<void> {
    let invitation: InvitationLink | null = null;
    await this.dialogs.confirm(
      t('Nouveau lien'),
      t('Le lien déjà donné à {{name}} ne marchera plus.', { name: user.displayName }),
      t('Créer un nouveau lien'),
      async () => {
        invitation = await firstValueFrom(
          this.http.post<InvitationLink>(`/api/users/${user.id}/invitation`, null),
        );
      },
    );
    if (invitation) await this.dialogs.open(InvitationDialog, { invitation });
  }

  protected async remove(user: User): Promise<void> {
    const done = await this.dialogs.confirm(
      t('Supprimer un utilisateur'),
      t('{{name}} perdra tout de suite son accès au compte.', { name: user.displayName }),
      t('Supprimer'),
      () => firstValueFrom(this.http.delete(`/api/users/${user.id}`)),
    );
    if (done) this.users.reload();
  }
}
