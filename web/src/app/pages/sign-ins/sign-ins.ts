import { httpResource } from '@angular/common/http';
import { Component, computed, linkedSignal, signal } from '@angular/core';
import { describeBrowser } from '../../core/browser';
import { errorMessage } from '../../core/errors';
import { dateTime, periodOf } from '../../core/format';
import { latest } from '../../core/latest';
import { Page } from '../../core/models';
import { mark, t } from '../../core/translation';
import { TranslatePipe } from '@ngx-translate/core';
import { Band } from '../../shared/band';
import { Face } from '../../shared/face';
import { Pager } from '../../shared/pager';
import { SearchBox } from '../../shared/search-box';
import { HistoryFilter, everything } from '../devices/history-filter';

type Kind = 'success' | 'wrongPassword' | 'wrongCode' | 'locked';

interface SignIn {
  id: string;
  at: string;
  userId: string;
  displayName: string;
  email: string;
  avatarAt: string | null;
  kind: Kind;
  address: string | null;
  place: string | null;
  browser: string | null;
  /** Connexion par clé d'accès plutôt que par mot de passe. */
  passkey: boolean;
}

/** Des clés : traduites dans « rows ». */
const kindNames: Record<Kind, string> = {
  success: mark('Réussie'), wrongPassword: mark('Mauvais mot de passe'), wrongCode: mark('Mauvais second code'), locked: mark("Bloquée : trop d'essais"),
};

/** Qui s'est connecté, quand et d'où : pour repérer une connexion qui n'est pas la sienne. */
@Component({
  imports: [Band, Face, HistoryFilter, Pager, SearchBox, TranslatePipe],
  templateUrl: './sign-ins.html',
})
export class SignIns {
  protected readonly results = computed(() => [{ code: 'success', name: t('Réussies') }, { code: 'refused', name: t('Refusées') }]);
  protected readonly search = signal('');
  protected readonly choice = signal(everything);
  /** Une nouvelle recherche ramène à la première page. */
  protected readonly page = linkedSignal({ source: () => [this.search(), this.choice()], computation: () => 1 });

  protected readonly signIns = httpResource<Page<SignIn>>(() => {
    const { kind, from, to } = this.choice();
    return {
      url: '/api/sign-ins',
      params: { page: this.page(), ...(this.search() && { search: this.search() }), ...(kind && { kind }), ...periodOf(from, to) },
    };
  });
  protected readonly list = latest(this.signIns);
  /** La mention demandée par l'éditeur de la base des adresses IP, s'il y en a une. */
  protected readonly source = httpResource<{ source: { text: string; url: string } | null }>(() => '/api/sign-ins/source');
  protected readonly rows = computed(() =>
    (this.list()?.items ?? []).map((s) => ({
      ...s,
      person: { id: s.userId, displayName: s.displayName, avatarAt: s.avatarAt },
      when: dateTime(s.at), result: s.passkey ? t("Réussie, par clé d'accès") : t(kindNames[s.kind]), refused: s.kind !== 'success', device: describeBrowser(s.browser),
    })),
  );
  protected readonly filtered = computed(() => !!this.search() || Object.values(this.choice()).some(Boolean));
  protected readonly problem = computed(() => {
    const error = this.signIns.error();
    return error ? errorMessage(error) : null;
  });
}
