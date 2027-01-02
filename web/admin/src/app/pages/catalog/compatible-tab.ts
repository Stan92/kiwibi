import { HttpClient, httpResource } from '@angular/common/http';
import { Component, DestroyRef, computed, effect, inject, linkedSignal, signal } from '@angular/core';
import { errorMessage } from '@kiwibi/core/errors';
import { latest } from '@kiwibi/core/latest';
import { dateFormat, locale } from '@kiwibi/core/locale';
import { Page } from '@kiwibi/core/models';
import { Toasts } from '@kiwibi/core/toasts';
import { mark, t } from '@kiwibi/core/translation';
import { Dialogs } from '@kiwibi/shared/dialogs';
import { Pager } from '@kiwibi/shared/pager';
import { SearchBox } from '@kiwibi/shared/search-box';
import { TranslatePipe } from '@ngx-translate/core';
import { firstValueFrom } from 'rxjs';
import { background } from '../../core/live';

type Sort = 'worse' | 'gone' | 'added' | 'more' | 'words';
interface Release { id: string | null; version: string; count: number; servedAt: string | null; servedBy: string | null; }
interface Change { name: string; kind: string; sort: Sort; works: boolean; about: string | null; lost: string[]; gained: string[]; }

export interface CompatibleLists {
  inService: Release;
  machines: number;
  tried: number;
  before: Release[];
  ready: { id: string; version: string; foundAt: string; changes: Partial<Record<Sort, number>> } | null;
  lastCheck: { at: string; outcome: 'fine' | 'unreachable' | 'unreadable' | 'shrunk'; message: string | null } | null;
  nextCheckAt: string | null;
  canCheck: boolean;
  busy: boolean;
}

/** Du plus délicat au plus anodin : on relit d'abord ce qui peut décevoir un client. */
const sorts: { code: Sort; name: string }[] = [
  { code: 'worse', name: mark('Réponse moins bonne') },
  { code: 'gone', name: mark('Disparus') },
  { code: 'added', name: mark('Nouveaux') },
  { code: 'more', name: mark('En font plus') },
  { code: 'words', name: mark('Description changée') },
];

/** La liste des appareils du commerce compatibles : ce qui change, mise en service, retour en arrière. */
@Component({
  selector: 'kiwibi-compatible-tab',
  host: { class: 'kb-panel' },
  imports: [Pager, SearchBox, TranslatePipe],
  template: `
    @if (problem(); as message) {
      <div class="kb-alert" role="alert"><i class="bi bi-exclamation-triangle" aria-hidden="true"></i>{{ message }}</div>
    }
    @if (view(); as v) {
      <section class="card kb-service-sum" [class]="v.level" role="status">
        <i class="bi" [class]="v.icon" aria-hidden="true"></i>
        <div><h2 class="h3 mb-1">{{ v.title }}</h2><p class="mb-0">{{ v.text }}</p></div>
      </section>

      @if (v.ready; as ready) {
        <section class="card" aria-labelledby="compatible-changes">
          <div class="card-header kb-head"><h2 class="h3 mb-0" id="compatible-changes">{{ 'Ce qui change' | translate }}</h2></div>
          <div class="card-body pt-0">
            <div class="kb-chips mb-3" role="group" [attr.aria-label]="'Ce qui change' | translate">
              @for (s of v.sorts; track s.code) {
                <button type="button" class="btn btn-plain" [class.active]="s.code === sort()" [attr.aria-pressed]="s.code === sort()" (click)="sort.set(s.code)">{{ s.name }} ({{ s.count }})</button>
              }
            </div>
            <kiwibi-search [hint]="'Marque ou modèle' | translate" (search)="search.set($event)" />
          </div>
          @if (changes(); as found) {
            @if (rows().length) {
              <ul class="list-group list-group-flush">
                @for (c of rows(); track $index) {
                  <li class="list-group-item d-flex flex-wrap align-items-center gap-2">
                    <div class="flex-grow-1 kb-shrink">
                      <strong class="text-break">{{ c.name }}</strong>
                      <div class="small text-secondary">{{ c.detail }}</div>
                    </div>
                    <span class="kb-service-tag" [class]="c.level"><i class="bi" [class]="c.icon" aria-hidden="true"></i>{{ c.tag }}</span>
                  </li>
                }
              </ul>
            } @else {
              <p class="card-body text-secondary mb-0">{{ 'Aucun appareil ne correspond.' | translate }}</p>
            }
            <kiwibi-pager [label]="'appareils' | translate" [current]="found.number" [total]="found.total" [size]="found.size" (choose)="page.set($event)" />
          } @else {
            <p class="card-body text-secondary mb-0">{{ 'Chargement…' | translate }}</p>
          }
          <div class="card-body d-flex flex-wrap gap-2">
            <button type="button" class="btn btn-primary" (click)="serveReady(ready)">{{ 'Mettre en service' | translate }}</button>
            <button type="button" class="btn btn-plain" (click)="ignore(ready.id)">{{ 'Ignorer cette liste' | translate }}</button>
          </div>
        </section>
      }

      <section class="card" aria-labelledby="compatible-current">
        <div class="card-header kb-head">
          <h2 class="h3 mb-0" id="compatible-current">{{ 'Liste en service' | translate }}</h2>
          <span class="kb-service-tag good"><i class="bi bi-check-circle" aria-hidden="true"></i>{{ 'En service' | translate }}</span>
        </div>
        <div class="card-body pt-0">
          <dl class="kb-compatible-facts">
            @for (f of v.facts; track f.name) { <div><dt>{{ f.name }}</dt><dd>{{ f.value }}</dd></div> }
          </dl>
          @if (v.canCheck) {
            <button type="button" class="btn btn-plain" [disabled]="v.busy" (click)="check()">
              @if (v.busy) { <span class="spinner-border spinner-border-sm me-2" aria-hidden="true"></span>{{ 'Recherche en cours…' | translate }} }
              @else { {{ 'Chercher une nouvelle liste maintenant' | translate }} }
            </button>
          } @else {
            <p class="text-secondary mb-0">{{ "Aucune source n'est réglée sur ce serveur : la liste ne change qu'avec Kiwibi." | translate }}</p>
          }
        </div>
      </section>

      @if (v.before.length) {
        <section class="card" aria-labelledby="compatible-before">
          <div class="card-header kb-head"><h2 class="h3 mb-0" id="compatible-before">{{ 'Les autres listes' | translate }}</h2></div>
          <ul class="list-group list-group-flush">
            @for (r of v.before; track r.id) {
              <li class="list-group-item d-flex flex-wrap align-items-center gap-2">
                <div class="flex-grow-1 kb-shrink"><strong>{{ r.name }}</strong><div class="small text-secondary text-break">{{ r.detail }}</div></div>
                <button type="button" class="btn btn-plain btn-sm" [attr.aria-label]="r.label" (click)="goBack(r)">{{ 'Revenir à cette liste' | translate }}</button>
              </li>
            }
          </ul>
        </section>
      }
    } @else if (!problem()) {
      <p class="text-secondary">{{ 'Chargement…' | translate }}</p>
    }
  `,
})
export class CompatibleTab {
  private readonly http = inject(HttpClient);
  private readonly dialogs = inject(Dialogs);
  private readonly toasts = inject(Toasts);
  private readonly date = dateFormat({ day: 'numeric', month: 'long', year: 'numeric' });

  /** Augmente quand la page se relit seule, le temps d'une recherche. */
  private readonly polls = signal(0);
  private readonly resource = httpResource<CompatibleLists>(() => ({ url: '/api/compatible', ...(this.polls() ? { context: background } : {}) }));
  private readonly lists = latest(this.resource);
  protected readonly problem = computed(() => { const error = this.resource.error(); return error ? errorMessage(error) : null; });

  private readonly readyId = computed(() => this.lists()?.ready?.id ?? null);
  /** La première sorte qui a quelque chose ; le choix est gardé tant que la même liste attend. */
  protected readonly sort = linkedSignal<string | null, Sort>({
    source: this.readyId, computation: () => sorts.find((s) => this.lists()?.ready?.changes[s.code])?.code ?? 'added',
  });
  protected readonly search = signal('');
  protected readonly page = linkedSignal({ source: () => [this.readyId(), this.sort(), this.search()], computation: () => 1 });
  private readonly changesResource = httpResource<Page<Change>>(() => (this.readyId()
    ? { url: '/api/compatible/changes', params: { sort: this.sort(), search: this.search(), page: this.page() } } : undefined));
  protected readonly changes = latest(this.changesResource, () => `${this.readyId()} ${this.sort()}`);
  protected readonly rows = computed(() => (this.changes()?.items ?? []).map((c) => this.row(c)));

  protected readonly view = computed(() => {
    const l = this.lists();
    if (!l) return null;
    const number = new Intl.NumberFormat(locale());
    const check = l.lastCheck;
    const next = l.nextCheckAt ? this.date().format(new Date(l.nextCheckAt)) : null;
    const ready = l.ready && { ...l.ready, total: Object.values(l.ready.changes).reduce((sum, n) => sum + n, 0) };
    const bad = !ready && check?.message ? check : null;
    const refused = bad && bad.outcome !== 'unreachable';
    const served = l.inService.servedAt ? t('le {{date}}, par {{name}}', { date: this.date().format(new Date(l.inService.servedAt)), name: l.inService.servedBy ?? '' }) : t('Livrée avec Kiwibi');
    return {
      ready, canCheck: l.canCheck, busy: l.busy,
      level: ready || (bad && !refused) ? 'warning' : refused ? 'problem' : 'good',
      icon: ready || (bad && !refused) ? 'bi-exclamation-triangle' : refused ? 'bi-x-octagon' : 'bi-check-circle',
      title: ready ? t('Une nouvelle liste est prête') : refused ? t('La nouvelle liste a été refusée') : bad ? t("La recherche n'a pas abouti") : t('La liste est à jour'),
      text: ready ? t('Elle ne sert pas encore : relisez ce qui change, puis mettez-la en service.')
        : bad ? `${bad.message} ${t("Rien n'a changé pour les clients.")}`
        : l.canCheck ? t("Kiwibi en cherche une nouvelle le 1er de chaque mois. Vous la relisez avant qu'elle serve.") : t('Elle est livrée avec Kiwibi.'),
      sorts: sorts.map((s) => ({ code: s.code, name: t(s.name), count: number.format(ready?.changes[s.code] ?? 0), some: !!ready?.changes[s.code] })).filter((s) => s.some),
      facts: [
        { name: t('Appareils Zigbee'), value: number.format(l.inService.count) },
        { name: t('Machines Modbus'), value: number.format(l.machines) },
        { name: t('Essayés par nous'), value: number.format(l.tried) },
        { name: t('Mise en service'), value: served },
        ...(check ? [{ name: t('Dernière recherche'), value: this.date().format(new Date(check.at)) }] : []),
        ...(next ? [{ name: t('Prochaine recherche'), value: next }] : []),
      ],
      before: l.before.map((r) => {
        const name = r.servedAt ? t('Liste du {{date}}', { date: this.date().format(new Date(r.servedAt)) }) : t('Liste livrée avec Kiwibi');
        const size = t('{{count}} appareils Zigbee', { count: number.format(r.count) });
        return { id: r.id, name, label: t('Revenir à : {{name}}', { name }), detail: r.servedBy ? t('{{size}}, mise en service par {{name}}', { size, name: r.servedBy }) : t("{{size}}, toujours là, même sans Internet", { size }) };
      }),
    };
  });

  constructor() {
    // Une recherche dure moins d'une minute : la page la suit sans qu'on la recharge.
    let timer: ReturnType<typeof setTimeout> | undefined;
    effect(() => {
      if (!this.lists()?.busy || this.resource.isLoading()) return;
      clearTimeout(timer);
      timer = setTimeout(() => (this.polls() ? this.resource.reload() : this.polls.set(1)), 2000);
    });
    inject(DestroyRef).onDestroy(() => clearTimeout(timer));
  }

  private row(c: Change) {
    const words = (list: string[]) => list.join(', ').toLocaleLowerCase(locale());
    const what = c.about ?? c.kind;
    switch (c.sort) {
      case 'worse': return c.works
        ? { name: c.name, detail: t('Ne donne plus : {{list}}', { list: words(c.lost) }), level: 'warning', icon: 'bi-exclamation-triangle', tag: t('En fait moins') }
        : { name: c.name, detail: what, level: 'problem', icon: 'bi-x-octagon', tag: t('Ne marche plus') };
      case 'gone': return { name: c.name, detail: t('La nouvelle liste ne le connaît plus'), level: 'warning', icon: 'bi-exclamation-triangle', tag: t('Gardé tel quel') };
      case 'more': return { name: c.name, detail: c.gained.length ? t('Donne aussi : {{list}}', { list: words(c.gained) }) : what, level: 'good', icon: 'bi-check-circle', tag: t('En fait plus') };
      case 'words': return { name: c.name, detail: what, level: '', icon: 'bi-pencil', tag: t('Texte changé') };
      default: return c.works
        ? { name: c.name, detail: c.gained.length ? words(c.gained) : what, level: 'good', icon: 'bi-check-circle', tag: t('Marche') }
        : { name: c.name, detail: what, level: 'problem', icon: 'bi-x-octagon', tag: t('Ne marche pas') };
    }
  }

  protected async serveReady(ready: NonNullable<CompatibleLists['ready']>): Promise<void> {
    const { worse = 0, gone = 0 } = ready.changes;
    const text = [
      t('Tous les comptes la verront tout de suite, dans « Aide » et dans « Ajouter ». Les appareils déjà reliés ne changent pas.'),
      worse > 1 ? t('{{count}} appareils auront une réponse moins bonne.', { count: worse }) : worse ? t('1 appareil aura une réponse moins bonne.') : '',
      gone ? t('Les appareils disparus restent dans la liste.') : '',
      t("Vous pourrez revenir à la liste d'aujourd'hui."),
    ];
    if (await this.dialogs.confirm(t('Mettre cette liste en service ?'), text.filter(Boolean).join(' '), t('Mettre en service'), () => this.post('serve', { id: ready.id })))
      this.done(t('Nouvelle liste en service.'));
  }

  protected async goBack(release: { id: string | null; name: string }): Promise<void> {
    if (await this.dialogs.confirm(t('Revenir à cette liste ?'), t('{{name}} servira tout de suite à tous les comptes. Celle en service reste disponible ici.', { name: release.name }),
      t('Revenir à cette liste'), () => this.post('serve', { id: release.id }))) this.done(t('Liste remise en service.'));
  }

  protected async ignore(id: string): Promise<void> {
    if (await this.dialogs.confirm(t('Ignorer cette liste ?'), t('Elle ne sera plus proposée. Kiwibi vous montrera la suivante.'), t('Ignorer cette liste'), () => this.post(`${id}/ignore`, {})))
      this.done(t('Liste ignorée.'));
  }

  protected async check(): Promise<void> {
    try {
      await this.post('check', {});
      this.resource.reload();
    } catch (error) { this.toasts.failure(errorMessage(error)); }
  }

  private post(path: string, body: object): Promise<unknown> {
    return firstValueFrom(this.http.post(`/api/compatible/${path}`, body));
  }

  private done(text: string): void {
    this.toasts.success(text);
    this.search.set('');
    this.resource.reload();
  }
}
