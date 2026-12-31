import { HttpClient, HttpErrorResponse, httpResource } from '@angular/common/http';
import { Component, computed, effect, inject, signal, untracked } from '@angular/core';
import { Clock } from '@kiwibi/core/clock';
import { errorMessage } from '@kiwibi/core/errors';
import { ago } from '@kiwibi/core/format';
import { latest } from '@kiwibi/core/latest';
import { dateFormat, locale } from '@kiwibi/core/locale';
import { Toasts } from '@kiwibi/core/toasts';
import { t } from '@kiwibi/core/translation';
import { Band } from '@kiwibi/shared/band';
import { TranslatePipe } from '@ngx-translate/core';
import { firstValueFrom } from 'rxjs';
import { background } from '../core/live';

type Level = 'good' | 'unknown' | 'warning' | 'problem';
type Subject = 'backups' | 'disk' | 'mails' | 'certificates' | 'services';
interface MailCount { sent: number; refused: number; failed: number; }

export interface ServiceState {
  at: string;
  level: Level;
  backups: { level: Level; doneAt: string | null; failedAt: string | null; bytes: number | null; totalBytes: number | null; days: { day: string; done: boolean; failed: boolean }[] };
  disk: { level: Level; free: number; total: number; fullInDays: number | null; databaseBytes: number; memoryUsed: number | null; memoryTotal: number | null; upSince: string | null };
  mails: { level: Level; connects: boolean | null; sentAt: string | null; failedAt: string | null; today: MailCount; week: MailCount };
  certificates: { level: Level; items: { host: string; endsAt: string | null }[] };
  services: { level: Level; items: { name: string; answers: boolean; essential: boolean }[] };
  incidents: { subject: Subject; since: string; told: boolean; endedAt: string | null }[];
}

const icons: Record<Level, string> = {
  good: 'bi-check-circle', unknown: 'bi-question-circle', warning: 'bi-exclamation-triangle', problem: 'bi-x-octagon',
};
const DAY = 86_400_000;

/** « 1,4 Go » : la taille d'une sauvegarde, d'une base ou d'un disque. */
function size(bytes: number): string {
  const units = [t('octets'), t('Ko'), t('Mo'), t('Go'), t('To')];
  let step = 0;
  for (; bytes >= 1000 && step < units.length - 1; step++) bytes /= 1000;
  return `${new Intl.NumberFormat(locale(), { maximumFractionDigits: bytes < 10 && step > 0 ? 1 : 0 }).format(bytes)} ${units[step]}`;
}

/** Le serveur va-t-il bien ? Une phrase d'abord, puis un bloc par point surveillé. Réservée aux super administrateurs. */
@Component({
  imports: [Band, TranslatePipe],
  template: `
    <kiwibi-band [heading]="'État du service' | translate" [home]="'Administration' | translate" />
    <div class="kb-content">
      @if (failed()) {
        <div class="kb-alert" role="alert">
          <i class="bi bi-exclamation-triangle" aria-hidden="true"></i>
          <span class="flex-grow-1">{{ "L'état du service ne se lit pas pour le moment." | translate }}</span>
          <button type="button" class="btn btn-plain" (click)="resource.reload()">{{ 'Réessayer' | translate }}</button>
        </div>
      }
      @if (view(); as v) {
        <section class="card kb-service-sum" [class]="v.level" role="status">
          <i class="bi" [class]="icons[v.level]" aria-hidden="true"></i>
          <div><h2 class="h3 mb-1">{{ v.title }}</h2><p class="mb-0">{{ v.text }}</p>
            <p class="small text-secondary mb-0">{{ 'Vérifié {{when}}' | translate: { when: v.checked } }}</p></div>
        </section>
        <div class="kb-service">
          @for (block of v.blocks; track block.key) {
            <section class="card" [attr.aria-labelledby]="'health-' + block.key">
              <div class="card-header kb-head">
                <h2 class="h3 mb-0" [id]="'health-' + block.key"><i class="bi me-2" [class]="block.icon" aria-hidden="true"></i>{{ block.name }}</h2>
                <span class="kb-service-tag ms-auto" [class]="block.level"><i class="bi" [class]="icons[block.level]" aria-hidden="true"></i>{{ block.state }}</span>
              </div>
              <div class="card-body pt-0">
                @if (block.main) { <p class="fs-5 fw-semibold mb-0">{{ block.main }}</p> }
                @if (block.key === 'backups' && v.days.length) {
                  <div>
                    <div class="kb-service-days" role="img" [attr.aria-label]="v.daysLabel">
                      @for (d of v.days; track d.day) { <span [class.missed]="!d.done" [class.today]="d.waiting" [title]="d.label"></span> }
                    </div>
                    <span class="small text-secondary">{{ v.daysLabel }}</span>
                  </div>
                }
                @if (block.key === 'disk') {
                  <div class="kb-service-meter" [class]="block.level" role="img" [attr.aria-label]="'{{percent}} % utilisés' | translate: { percent: v.used }"><span [style.width.%]="v.used"></span></div>
                }
                @if (block.rows.length) {
                  <dl class="mb-0">
                    @for (row of block.rows; track row.name) {
                      <div><dt>@if (row.level) {<i class="bi me-2 kb-service-icon" [class]="icons[row.level] + ' ' + row.level" aria-hidden="true"></i>}{{ row.name }}</dt><dd>{{ row.value }}</dd></div>
                    }
                  </dl>
                }
                @if (block.advice) {
                  <div class="kb-service-do"><strong>{{ 'Que faire ?' | translate }}</strong><div>{{ block.advice }}</div>
                    @if (block.command) { <code>{{ block.command }}</code> }</div>
                }
                @if (block.key === 'mails' && v.canTry) {
                  <button type="button" class="btn btn-plain kb-service-try" [disabled]="trying()" (click)="tryMail()">{{ "M'envoyer un e-mail d'essai" | translate }}</button>
                }
              </div>
            </section>
          }
        </div>
        <section class="card" aria-labelledby="health-past">
          <div class="card-header kb-head"><h2 class="h3 mb-0" id="health-past">{{ "Ce qui s'est passé" | translate }}</h2></div>
          @if (v.past.length) {
            <ul class="list-group list-group-flush">
              @for (p of v.past; track p.key) {
                <li class="list-group-item"><strong>{{ p.name }}</strong><div class="small text-secondary">{{ p.text }}</div></li>
              }
            </ul>
          } @else {
            <p class="card-body pt-0 text-secondary mb-0">{{ "Aucun souci n'a été noté." | translate }}</p>
          }
        </section>
      } @else if (!failed()) {
        <p class="text-secondary">{{ 'Chargement…' | translate }}</p>
      }
    </div>
  `,
})
export class Service {
  private readonly http = inject(HttpClient);
  private readonly toasts = inject(Toasts);
  private readonly clock = inject(Clock);
  private readonly version = signal(0);
  /** Le serveur se vérifie chaque minute : la page suit. Ces relectures ne prolongent pas la session. */
  protected readonly resource = httpResource<ServiceState>(() => ({ url: '/api/service', ...(this.version() ? { context: background } : {}) }));
  private readonly state = latest(this.resource);
  protected readonly failed = computed(() => (this.resource.error() as HttpErrorResponse | undefined) !== undefined);
  protected readonly trying = signal(false);
  protected readonly icons = icons;

  private readonly moment = dateFormat({ day: 'numeric', month: 'long', hour: '2-digit', minute: '2-digit' });
  private readonly date = dateFormat({ day: 'numeric', month: 'long', timeZone: 'UTC' });

  constructor() {
    let read = Date.now();
    effect(() => {
      const now = this.clock.now();
      if (now - read < 60_000) return;
      read = now;
      untracked(() => this.version.update((n) => n + 1));
    });
  }

  private readonly names = computed<Record<Subject, string>>(() => ({
    backups: t('Sauvegardes'), disk: t('Disque'), mails: t('E-mails'), certificates: t('Certificats'), services: t('Ce qui fait marcher Kiwibi'),
  }));

  protected readonly view = computed(() => {
    const s = this.state();
    if (!s) return null;
    const now = this.clock.now();
    const blocks = [this.backups(s, now), this.disk(s, now), this.mails(s, now), this.certificates(s, now), this.services(s)];
    const bad = blocks.filter((b) => b.level === 'problem' || b.level === 'warning').map((b) => b.name);
    const unknown = blocks.filter((b) => b.level === 'unknown').map((b) => b.name);
    const list = (names: string[]) => new Intl.ListFormat(locale(), { type: 'conjunction' }).format(names);
    const days = s.backups.days.map((d) => ({
      // La sauvegarde du jour n'est pas manquée tant que les 26 heures ne sont pas passées.
      day: d.day, done: d.done, waiting: !d.done && !d.failed && now - Date.parse(d.day) < DAY,
      label: `${this.date().format(new Date(d.day))} : ${d.done ? t('faite') : d.failed ? t('en échec') : t('pas faite')}`,
    }));
    const [done, counted] = [days.filter((d) => d.done).length, days.filter((d) => !d.waiting).length];
    return {
      level: s.level, blocks, days, canTry: s.mails.connects !== null,
      daysLabel: counted === 1 ? t('{{done}} sur 1 jour', { done }) : t('{{done}} sur les {{total}} derniers jours', { done, total: counted }),
      used: s.disk.total ? Math.round(100 - (100 * s.disk.free) / s.disk.total) : 0,
      checked: ago(s.at, now),
      title: s.level === 'problem' ? t('Une action est nécessaire') : s.level === 'warning' ? t("À surveiller, sans urgence")
        : s.level === 'unknown' ? t("Rien à signaler pour l'instant") : t('Tout va bien'),
      text: bad.length ? t('À regarder : {{names}}.', { names: list(bad) })
        : unknown.length ? t('Pas encore vérifié : {{names}}.', { names: list(unknown) }) : t('Rien à faire. Vous recevrez un e-mail si cela change.'),
      past: s.incidents.map((i) => ({
        key: i.subject + i.since, name: this.names()[i.subject],
        text: [
          i.endedAt ? t('Du {{from}} au {{to}}', { from: this.moment().format(new Date(i.since)), to: this.moment().format(new Date(i.endedAt)) })
            : t('Depuis le {{from}}, toujours en cours', { from: this.moment().format(new Date(i.since)) }),
          i.told ? t('e-mail envoyé') : t("pas d'e-mail envoyé"),
        ].join(' · '),
      })),
    };
  });

  private block(key: Subject, icon: string, level: Level, state: string, main: string, rows: { name: string; value: string; level?: Level }[], advice = '', command = '') {
    return { key, icon, level, state, main, rows, advice, command, name: this.names()[key] };
  }

  private backups({ backups: b }: ServiceState, now: number) {
    const rows = [];
    if (b.bytes !== null) rows.push({ name: t('Taille de la dernière'), value: size(b.bytes) });
    if (b.totalBytes !== null) rows.push({ name: t('Toutes celles gardées'), value: size(b.totalBytes) });
    if (b.failedAt && b.level !== 'good') rows.push({ name: t('Dernier échec'), value: this.moment().format(new Date(b.failedAt)) });
    return this.block('backups', 'bi-archive', b.level,
      b.level === 'good' ? t('À jour') : b.level === 'problem' ? t('En retard') : b.level === 'warning' ? t('Dernière en échec') : t('Pas encore vues'),
      b.doneAt ? t('Dernière : {{when}}', { when: ago(b.doneAt, now) }) : t('Aucune notée'), rows,
      b.level === 'good' ? '' : b.level === 'unknown'
        ? t("La première apparaîtra ici après la prochaine sauvegarde. Pour ne pas attendre, lancez-la sur le serveur, dans le dossier de Kiwibi :")
        : t('Lancez-la sur le serveur, dans le dossier de Kiwibi : la raison de son échec s\'affichera.'),
      b.level === 'good' ? '' : './backup.sh');
  }

  private disk({ disk: d }: ServiceState, now: number) {
    const rows = [{ name: t('Base de Kiwibi'), value: size(d.databaseBytes) }];
    if (d.fullInDays !== null && d.fullInDays < 365)
      rows.unshift({ name: t('Au rythme actuel'), value: d.fullInDays > 1 ? t('plein dans {{count}} jours environ', { count: d.fullInDays }) : t('plein demain') });
    if (d.memoryUsed !== null && d.memoryTotal !== null)
      rows.push({ name: t('Mémoire'), value: t('{{used}} utilisés sur {{total}}', { used: size(d.memoryUsed), total: size(d.memoryTotal) }) });
    if (d.upSince) rows.push({ name: t('Serveur redémarré'), value: ago(d.upSince, now) });
    return this.block('disk', 'bi-hdd', d.level,
      d.level === 'good' ? t('Au large') : d.level === 'problem' ? t('Presque plein') : t('Se remplit'),
      t('{{percent}} % libres ({{free}} sur {{total}})', { percent: d.total ? Math.round((100 * d.free) / d.total) : 0, free: size(d.free), total: size(d.total) }), rows,
      d.level === 'good' ? '' : t('Gardez moins de sauvegardes, ou copiez-les ailleurs. Regardez aussi ce que prennent vos autres projets sur ce serveur.'));
  }

  private mails({ mails: m }: ServiceState, now: number) {
    const count = (c: MailCount) => [
      c.sent > 1 ? t('{{count}} envoyés', { count: c.sent }) : t('{{count}} envoyé', { count: c.sent }),
      ...(c.refused ? [c.refused > 1 ? t('{{count}} refusés (adresse inconnue)', { count: c.refused }) : t('{{count}} refusé (adresse inconnue)', { count: c.refused })] : []),
      ...(c.failed ? [t('{{count}} en échec', { count: c.failed })] : []),
    ].join(', ');
    return this.block('mails', 'bi-envelope', m.level,
      m.level === 'good' ? t('Partent') : m.level === 'problem' ? t('Ne partent plus') : m.level === 'warning' ? t('Un échec') : t('Pas réglés'),
      m.sentAt ? t('Dernier envoyé {{when}}', { when: ago(m.sentAt, now) }) : t('Aucun envoyé depuis 7 jours'),
      [{ name: t("Aujourd'hui"), value: count(m.today) }, { name: t('7 derniers jours'), value: count(m.week) }],
      m.level === 'problem' ? t("Vérifiez votre compte chez le service d'envoi (crédit, mot de passe, blocage). Les alertes et les invitations n'arrivent plus à vos clients.")
        : m.level === 'unknown' ? t("Aucun serveur d'envoi d'e-mails n'est réglé.") : '');
  }

  private certificates({ certificates: c }: ServiceState, now: number) {
    return this.block('certificates', 'bi-shield-lock', c.level,
      c.level === 'good' ? t('Valables') : c.level === 'unknown' ? t('Pas encore vus') : t('À renouveler'), '',
      c.items.map((i) => {
        const days = i.endsAt ? Math.floor((Date.parse(i.endsAt) - now) / DAY) : 0;
        return {
          name: i.host === 'cards' ? t('Liaison des cartes') : i.host,
          value: !i.endsAt ? t('ne se lit pas') : days < 0 ? t('terminé')
            : days > 730 ? t('encore {{count}} ans', { count: Math.floor(days / 365) }) : days > 1 ? t('encore {{count}} jours', { count: days }) : t('encore {{count}} jour', { count: days }),
        };
      }),
      c.level === 'warning' || c.level === 'problem' ? t('Un certificat se renouvelle seul environ un mois avant sa fin. Regardez sur le serveur pourquoi il ne l\'a pas fait.') : '');
  }

  private services({ services: s }: ServiceState) {
    const names: Record<string, string> = {
      kiwibi: 'Kiwibi', database: t('Base de données'), mosquitto: t('Mosquitto (liaison des cartes)'), redis: 'Redis',
      video: t('Serveur vidéo'), grafana: 'Grafana', loki: t('Loki (journaux)'), prometheus: t('Prometheus (mesures techniques)'),
    };
    return this.block('services', 'bi-diagram-3', s.level,
      s.level === 'good' ? t('Tout répond') : s.level === 'problem' ? t('En panne') : t('Un service ne répond pas'), '',
      s.items.map((i) => ({ name: names[i.name] ?? i.name, value: i.answers ? t('répond') : t('ne répond pas'), level: (i.answers ? 'good' : i.essential ? 'problem' : 'warning') as Level })),
      s.level === 'good' ? '' : t('Regardez son journal sur le serveur, puis relancez-le.'));
  }

  protected async tryMail(): Promise<void> {
    this.trying.set(true);
    try {
      await firstValueFrom(this.http.post('/api/service/mail', null));
      this.toasts.success(t("E-mail d'essai envoyé : regardez votre boîte de réception."));
    } catch (error) {
      this.toasts.failure(errorMessage(error as HttpErrorResponse));
    } finally {
      this.trying.set(false);
    }
  }
}
