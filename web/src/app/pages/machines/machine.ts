import { HttpClient, httpResource } from '@angular/common/http';
import { Component, DestroyRef, computed, effect, inject, input, linkedSignal, signal, untracked } from '@angular/core';
import { Router } from '@angular/router';
import { TranslatePipe } from '@ngx-translate/core';
import { firstValueFrom } from 'rxjs';
import { errorMessage } from '../../core/errors';
import { latest } from '../../core/latest';
import {
  MAX_VALUES, MachineBox, MachineBoxes, MachineCell, MachineLine, MachineModel, MachineSheet, MachineView, MachineWay, MachineWords, ModelFound, SPEEDS, TrialItem,
  lineText, modelName, trialText,
} from '../../core/machines';
import { Park } from '../../core/park';
import { ValueRule } from '../../core/sensors';
import { Toasts } from '../../core/toasts';
import { mark, t } from '../../core/translation';
import { Band } from '../../shared/band';
import { SearchBox } from '../../shared/search-box';
import { MachineExplore } from './machine-explore';
import { MachineSilent } from './machine-silent';
import { MachineValue } from './machine-value';

type Step = 'box' | 'model' | 'values' | 'explore' | 'read';
interface Trials {
  problem: string | null;
  silent: boolean;
  values: { path: string; item: TrialItem | null }[];
}

/** Le temps entre deux lectures pendant que l'on regarde cette page. */
const AGAIN = 4_000;
/** Au-delà, une liste à cocher ne se parcourt plus : elle se filtre. */
const LISTED = 60;
const rhythms = [
  { seconds: 5, name: mark('Toutes les 5 secondes') }, { seconds: 30, name: mark('Toutes les 30 secondes') }, { seconds: 60, name: mark('Toutes les minutes') },
  { seconds: 300, name: mark('Toutes les 5 minutes') }, { seconds: 900, name: mark("Tous les quarts d'heure") }, { seconds: 3600, name: mark('Toutes les heures') },
];

/** Ajouter une machine Modbus, ou changer ce que Kiwibi en lit. Rien n'est enregistré avant la fin. */
@Component({
  imports: [Band, MachineExplore, MachineSilent, MachineValue, SearchBox, TranslatePipe],
  templateUrl: './machine.html',
})
export class MachinePage {
  /** L'appareil d'une machine déjà ajoutée. Absent : une nouvelle. */
  readonly id = input<string>();
  /** Un modèle déjà choisi dans le catalogue, et son nom. */
  readonly asked = input<string | undefined>(undefined, { alias: 'model' });
  readonly called = input<string>();

  private readonly http = inject(HttpClient);
  private readonly router = inject(Router);
  private readonly toasts = inject(Toasts);
  protected readonly park = inject(Park);
  private readonly boxes = inject(MachineBoxes);
  protected readonly speeds = SPEEDS;
  protected readonly most = MAX_VALUES;

  // Ce que l'on est en train de décrire.
  protected readonly step = signal<Step>('box');
  protected readonly way = signal<MachineWay>({ boxId: '', line: '', unit: 1, speed: 9600, parity: 'N', stopBits: 1 });
  protected readonly wired = signal(true);
  protected readonly name = signal('');
  protected readonly placeId = linkedSignal(() => this.park.places()?.[0]?.id ?? '');
  protected readonly model = signal<MachineModel | null>(null);
  private readonly modelName = signal<string | null>(null);
  protected readonly rules = signal<ValueRule[]>([]);
  protected readonly every = signal(30);
  protected readonly cell = signal<MachineCell | null>(null);

  protected readonly busy = signal(false);
  protected readonly problem = signal<string | null>(null);
  protected readonly failure = computed(() => (this.keptResource.error() ? errorMessage(this.keptResource.error()) : null));

  private readonly wordsResource = httpResource<MachineWords>(() => '/api/machines/words');
  protected readonly words = latest(this.wordsResource);
  private readonly keptResource = httpResource<MachineView>(() => (this.id() ? `/api/machines/${encodeURIComponent(this.id()!)}` : undefined));

  protected readonly heading = computed(() => (this.id() ? t('Les valeurs de la machine') : t('Ajouter une machine')));
  protected readonly parent = computed(() => this.id() ? { name: t('Sa page'), link: `/devices/${this.id()}` } : { name: t('Appareils'), link: '/devices' });
  protected readonly back = computed<{ step: Step; name: string } | null>(() => {
    switch (this.step()) {
      case 'model': return { step: 'box', name: t('Le boîtier') };
      case 'values': return this.id() ? null : { step: 'model', name: t('La machine') };
      case 'read': return this.cell() ? { step: 'explore', name: t('Explorer la machine') } : { step: 'values', name: t('Ses valeurs') };
      case 'explore': return { step: 'values', name: t('Ses valeurs') };
      default: return null;
    }
  });

  /** Chaque boîtier, une fois par endroit où une machine peut être branchée. */
  protected readonly ways = computed(() => this.boxes.all()?.flatMap((box) => box.lines.map((line) => ({
    key: `${box.id} ${line.id}`, box, line,
    detail: `${box.online ? t('En ligne') : t('Hors ligne')} · ${lineText(line, box.lines.length > 1)}`,
  }))));

  // Les modèles déjà décrits.
  protected readonly search = signal('');
  private readonly modelsResource = httpResource<{ count: number; found: ModelFound[] }>(() => (this.id() ? undefined : { url: '/api/machines/models', params: { search: this.search() } }));
  private readonly models = latest(this.modelsResource);
  protected readonly known = computed(() => this.models()?.count ?? 0);
  protected readonly found = computed(() => this.models()?.found ?? []);
  protected readonly searching = this.modelsResource.isLoading;
  protected readonly nameOfModel = modelName;

  // Ce que la machine répond en ce moment.
  protected readonly asking = signal(false);
  protected readonly silent = signal(false);
  protected readonly trouble = signal<string | null>(null);
  protected readonly answers = signal<ReadonlyMap<string, TrialItem | null> | null>(null);
  private timer: ReturnType<typeof setTimeout> | undefined;
  /** Une réponse partie avant un changement ne vaut plus rien. */
  private turn = 0;

  protected readonly full = computed(() => this.rules().length >= MAX_VALUES);
  protected readonly rows = computed(() => this.rules().map((rule) => {
    const item = this.answers()?.get(rule.path);
    const name = item?.name || this.nameOf(rule);
    return {
      rule, name, now: item ? trialText(item) : item === null ? t('Refusée') : '…', drop: t('Retirer {{name}}', { name }),
      where: t('Case {{number}}', { number: rule.path.split(':')[1] }),
    };
  }));

  protected readonly filter = signal('');
  private readonly matching = computed(() => {
    const words = this.filter().toLowerCase().split(/\s+/).filter(Boolean);
    return (this.model()?.values ?? []).filter((v) => words.every((w) => `${v.name} ${v.group ?? ''}`.toLowerCase().includes(w)));
  });
  protected readonly listed = computed(() => {
    const on = new Set(this.rules().map((r) => r.path));
    return this.matching().slice(0, LISTED).map((value) => ({ value, on: on.has(value.rule.path), detail: [value.group, value.rule.unit].filter(Boolean).join(', ') }));
  });
  protected readonly hidden = computed(() => Math.max(0, this.matching().length - LISTED));

  /** Le rythme enregistré peut venir d'ailleurs : il reste alors proposé tel quel. */
  protected get rhythms(): { seconds: number; name: string }[] {
    return rhythms.some((r) => r.seconds === this.every()) ? rhythms : [{ seconds: this.every(), name: t('Toutes les {{count}} secondes', { count: this.every() }) }, ...rhythms];
  }

  constructor() {
    this.boxes.reload();
    effect(() => {
      const kept = this.keptResource.hasValue() ? this.keptResource.value() : null;
      if (kept) untracked(() => this.open(kept));
    });
    // Sur l'écran de ses valeurs, et seulement là : l'exploration parle déjà à la machine.
    effect(() => {
      const ready = this.step() === 'values' && !!this.way().boxId;
      this.way();
      this.rules();
      untracked(() => {
        clearTimeout(this.timer);
        this.turn++;
        if (ready) void this.ask();
      });
    });
    inject(DestroyRef).onDestroy(() => {
      this.turn++;
      clearTimeout(this.timer);
    });
  }

  private open(kept: MachineView): void {
    const { line, unit, speed, parity, stopBits, every, rule } = kept.sheet;
    this.wired.set(this.boxes.all()?.find((b) => b.id === kept.boxId)?.lines.find((l) => l.id === line)?.wired ?? true);
    this.every.set(every);
    this.modelName.set(rule.model);
    this.rules.set(rule.values.filter((v) => v.use !== 'ignore'));
    this.way.set({ boxId: kept.boxId ?? '', line, unit, speed, parity, stopBits });
    this.step.set('values');
  }

  protected chooseBox(box: MachineBox, line: MachineLine): void {
    this.wired.set(line.wired);
    this.join({ boxId: box.id, line: line.id });
    if (this.park.places()?.some((p) => p.id === box.placeId)) this.placeId.set(box.placeId);
    this.step.set('model');
    if (this.asked() && !this.model()) void this.chooseModel({ id: this.asked()!, vendor: '', model: this.called() ?? '', about: '' });
  }

  protected async chooseModel(found: ModelFound): Promise<void> {
    if (this.busy()) return;
    this.busy.set(true);
    try {
      const model = await firstValueFrom(this.http.post<MachineModel>('/api/machines/models', { id: found.id }));
      this.model.set(model);
      this.modelName.set(model.name);
      this.rules.set(model.values.filter((v) => v.chosen).map((v) => v.rule));
      this.join({ unit: model.unit, speed: model.speed, parity: model.parity, stopBits: model.stopBits });
      if (!this.name().trim()) this.name.set(found.model);
      this.step.set('values');
    } catch (error) {
      this.toasts.failure(errorMessage(error));
    } finally {
      this.busy.set(false);
    }
  }

  protected chooseNone(): void {
    if (this.model()) this.rules.set([]);
    this.model.set(null);
    this.modelName.set(null);
    this.step.set('values');
  }

  protected join(change: Partial<MachineWay>): void {
    this.way.update((way) => ({ ...way, ...change }));
    this.answers.set(null);
    this.silent.set(false);
  }

  protected toggle(rule: ValueRule): void {
    this.rules.update((rules) => (rules.some((r) => r.path === rule.path) ? rules.filter((r) => r.path !== rule.path) : [...rules, rule]));
  }

  protected add(rule: ValueRule): void {
    this.rules.update((rules) => [...rules.filter((r) => r.path !== rule.path), rule]);
    this.step.set('values');
  }

  /** La machine s'est tue pendant l'exploration ou une lecture : de quoi la retrouver est sur l'écran de ses valeurs. */
  protected quiet(): void {
    this.silent.set(true);
    this.answers.set(null);
    this.step.set('values');
  }

  /** Relit ses valeurs, tant que cet écran reste ouvert. Sans valeur choisie, une case suffit pour savoir si elle répond. */
  protected async ask(): Promise<void> {
    clearTimeout(this.timer);
    const turn = ++this.turn;
    const [way, values] = [this.way(), this.rules()];
    this.asking.set(true);
    try {
      if (values.length) {
        const trials = await firstValueFrom(this.http.post<Trials>('/api/machines/try', { way, values }));
        if (turn !== this.turn) return;
        this.trouble.set(trials.problem);
        this.silent.set(trials.silent);
        if (!trials.silent && !trials.problem) this.answers.set(new Map(trials.values.map((v) => [v.path, v.item])));
      } else {
        const cells = await firstValueFrom(this.http.post<{ silent: boolean }>('/api/machines/cells', { way, cells: ['input:1'] }));
        if (turn !== this.turn) return;
        this.trouble.set(null);
        this.silent.set(cells.silent);
        this.answers.set(cells.silent ? null : new Map());
      }
      // Une machine muette fait attendre toute la ligne : c'est à la personne de réessayer.
      if (!this.silent() && values.length) this.timer = setTimeout(() => void this.ask(), AGAIN);
    } catch (error) {
      if (turn === this.turn) this.trouble.set(errorMessage(error));
    } finally {
      if (turn === this.turn) this.asking.set(false);
    }
  }

  protected async save(): Promise<void> {
    if (this.busy()) return;
    this.busy.set(true);
    this.problem.set(null);
    const { boxId, ...reach } = this.way();
    const sheet: MachineSheet = { ...reach, every: this.every(), rule: { model: this.modelName(), values: this.rules() } };
    try {
      let id = this.id();
      if (id) await firstValueFrom(this.http.put(`/api/machines/${encodeURIComponent(id)}`, sheet));
      else {
        id = (await firstValueFrom(this.http.post<{ id: string }>('/api/machines', { boxId, name: this.name(), placeId: this.placeId(), sheet }))).id;
        this.park.reload();
      }
      this.toasts.success(this.id() ? t('Enregistré.') : t('« {{name}} » est prêt.', { name: this.name() }));
      await this.router.navigate(['/devices', id]);
    } catch (error) {
      this.problem.set(errorMessage(error));
      this.busy.set(false);
    }
  }

  /** Null : rien d'écrit, ou pas un nombre. */
  protected number(event: Event): number | null {
    const value = (event.target as HTMLInputElement).valueAsNumber;
    return Number.isFinite(value) ? value : null;
  }

  private nameOf(rule: ValueRule): string {
    const words = this.words();
    const kind = words?.measures.find((m) => m.code === rule.measure)?.name ?? words?.states.find((s) => s.use === rule.use)?.name;
    return rule.name ?? kind ?? '';
  }
}
