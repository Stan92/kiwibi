import { httpResource } from '@angular/common/http';
import { Component, computed, linkedSignal, signal } from '@angular/core';
import { TranslatePipe } from '@ngx-translate/core';
import { errorMessage } from '../../core/errors';
import { periodOf } from '../../core/format';
import { latest } from '../../core/latest';
import { Page } from '../../core/models';
import { mark, t } from '../../core/translation';
import { Band } from '../../shared/band';
import { Pager } from '../../shared/pager';
import { HistoryFilter, everything } from '../devices/history-filter';
import { SettingChangeTable } from './setting-change-table';

type Subject = 'account' | 'place' | 'device' | 'member' | 'rule' | 'scenario' | 'schedule' | 'webhook' | 'wall' | 'aiKey' | 'assistance' | 'room' | 'scene' | 'pass' | 'sensor' | 'dataKey' | 'ownAi';
type Origin = 'person' | 'assistant' | 'assistance' | 'kiwibi';

/** Une ligne de l'historique, déjà écrite par le serveur dans la langue de la page. */
export interface SettingChange {
  id: string;
  at: string;
  subject: Subject;
  action: 'created' | 'updated' | 'trashed' | 'restored' | 'deleted';
  subjectName: string;
  actionName: string;
  targetId: string;
  targetName: string;
  origin: Origin;
  authorId: string | null;
  author: string;
  changes: string[];
}

/** Des clés : traduites dans « subjects ». */
const subjectNames: Record<Subject, string> = {
  place: mark('Lieux'), room: mark('Pièces'), device: mark('Appareils'), member: mark('Membres'), rule: mark("Règles d'alerte"),
  scenario: mark('Scénarios'), schedule: mark('Programmations'), scene: mark('Ambiances'), webhook: mark('Webhooks'), wall: mark('Écrans muraux'),
  account: mark('Compte'), aiKey: mark("Clés d'IA"), assistance: mark("Accès d'assistance"), pass: mark('Accès de passage'), sensor: mark('Capteurs à qualifier'),
  dataKey: mark('Accès en lecture'), ownAi: mark('Votre propre IA'),
};

/** Qui a changé un réglage du compte, et quand : utile dès qu'un compte est partagé. */
@Component({
  imports: [Band, HistoryFilter, Pager, SettingChangeTable, TranslatePipe],
  templateUrl: './history.html',
})
export class HistoryPage {
  protected readonly subjects = computed(() =>
    (Object.keys(subjectNames) as Subject[]).map((code) => ({ code, name: t(subjectNames[code]) })));
  protected readonly choice = signal(everything);
  /** Un autre filtre ramène à la première page. */
  protected readonly page = linkedSignal({ source: () => this.choice(), computation: () => 1 });

  protected readonly changes = httpResource<Page<SettingChange>>(() => {
    const { kind, from, to } = this.choice();
    return { url: '/api/history', params: { page: this.page(), ...(kind && { subject: kind }), ...periodOf(from, to) } };
  });
  protected readonly list = latest(this.changes);
  protected readonly filtered = computed(() => Object.values(this.choice()).some(Boolean));
  protected readonly problem = computed(() => {
    const error = this.changes.error();
    return error ? errorMessage(error) : null;
  });
}
