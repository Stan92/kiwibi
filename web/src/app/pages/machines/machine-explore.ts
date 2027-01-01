import { HttpClient } from '@angular/common/http';
import { Component, DestroyRef, OnInit, computed, inject, input, output, signal } from '@angular/core';
import { TranslatePipe } from '@ngx-translate/core';
import { firstValueFrom } from 'rxjs';
import { withUnit } from '../../core/catalog';
import { errorMessage } from '../../core/errors';
import { Area, BATCH, Followed, MachineCell, MachineWay, MachineWords, batches, follow, numberText, ranked } from '../../core/machines';
import { mark, t } from '../../core/translation';

/** Autant de cases par passage, dans chacune des deux tables de nombres. */
const RANGE = 50;
/** Le temps de souffle entre deux relectures : la ligne sert aussi aux autres machines. */
const PAUSE = 700;

const tables: Record<Area, string> = { input: mark('mesures'), holding: mark('réglages'), coil: mark('oui / non'), discrete: mark('oui / non') };

/** Ce que sait une machine sans notice : ses cases une à une, et celles que l'on fait bouger montent en tête. */
@Component({
  selector: 'kiwibi-machine-explore',
  host: { class: 'd-grid gap-3' },
  imports: [TranslatePipe],
  template: `
    <p class="kb-hint mb-0">
      <i class="bi bi-hand-index-thumb" aria-hidden="true"></i>
      <span><strong>{{ 'Faites bouger ce que vous cherchez.' | translate }}</strong>
        {{ 'Posez la main sur le capteur, ouvrez la porte, allumez la pompe : la bonne valeur monte en tête.' | translate }}</span>
    </p>
    @if (problem(); as text) {
      <div class="kb-alert" role="alert">
        <i class="bi bi-exclamation-triangle" aria-hidden="true"></i><span class="flex-grow-1">{{ text }}</span>
        <button type="button" class="btn btn-plain" (click)="run()">{{ 'Réessayer' | translate }}</button>
      </div>
    }
    <section class="card mb-0" [attr.aria-label]="'Les cases qui répondent' | translate">
      <div class="card-header"><h2 class="h3 mb-0">{{ title() }}</h2></div>
      <p class="card-body py-2 mb-0 small text-secondary" role="status">{{ status() }}</p>
      <ul class="list-unstyled mb-0">
        @for (row of rows(); track row.cell.key) {
          <li class="card-body border-top d-flex align-items-center gap-3 flex-wrap">
            <span class="kb-shrink flex-grow-1">
              <strong>{{ 'Case {{number}}' | translate: { number: row.cell.address } }}</strong>
              <span class="small text-secondary"> · {{ row.table | translate }}</span>
              @if (row.moves) { <span class="small text-success ms-2"><i class="bi bi-activity me-1" aria-hidden="true"></i>{{ 'elle bouge' | translate }}</span> }
              <span class="d-block small text-secondary">{{ row.maybe }}</span>
            </span>
            <span class="kb-code">{{ row.cell.word }}</span>
            <button type="button" class="btn btn-plain btn-sm" [attr.aria-label]="row.ask" (click)="pick.emit(row.cell)">{{ "C'est quoi ?" | translate }}</button>
          </li>
        }
      </ul>
      <div class="card-body border-top d-flex flex-wrap gap-2">
        @if (empty().length) {
          <button type="button" class="btn btn-plain" [attr.aria-pressed]="zeros()" (click)="zeros.set(!zeros())">
            {{ zeros() ? ('Cacher les cases à zéro ({{count}})' | translate: { count: empty().length }) : ('Montrer les cases à zéro ({{count}})' | translate: { count: empty().length }) }}
          </button>
        }
        <button type="button" class="btn btn-plain" [disabled]="scanning()" (click)="more()">{{ 'Explorer les {{count}} cases suivantes' | translate: { count: range * 2 } }}</button>
      </div>
      <p class="card-body border-top small text-secondary mb-0">{{ 'Une grosse machine a des centaines de cases, dont beaucoup de réglages : la notice reste alors le plus sûr.' | translate }}</p>
    </section>
  `,
})
export class MachineExplore implements OnInit {
  readonly way = input.required<MachineWay>();
  readonly words = input.required<MachineWords | null>();
  readonly pick = output<MachineCell>();
  readonly silent = output<void>();

  private readonly http = inject(HttpClient);
  protected readonly range = RANGE;
  private readonly cells = signal<Followed[]>([]);
  private readonly asked = signal(0);
  protected readonly scanning = signal(true);
  protected readonly zeros = signal(false);
  protected readonly problem = signal<string | null>(null);
  private from = 0;
  private gone = false;
  private running = false;

  protected readonly empty = computed(() => this.cells().filter((c) => !c.word && !c.moved));
  protected readonly title = computed(() => {
    const count = this.cells().length;
    return count === 1 ? t('1 case répond') : t('{{count}} cases répondent', { count });
  });
  protected readonly status = computed(() => this.scanning() ? t('Recherche… {{count}} cases essayées', { count: this.asked() })
    : t('Relues sans arrêt. {{count}} cases essayées ; celles que la machine refuse sont cachées.', { count: this.asked() }));
  protected readonly rows = computed(() => ranked(this.cells()).filter((c) => this.zeros() || c.word || c.moved).map((cell) => ({
    cell, table: tables[cell.area], moves: cell.moved > 0, ask: t("C'est quoi, la case {{number}} ?", { number: cell.address }),
    maybe: this.maybe(cell) ?? (cell.moved ? '' : t('Ne bouge pas : sans doute un réglage')),
  })));

  constructor() {
    inject(DestroyRef).onDestroy(() => (this.gone = true));
  }

  ngOnInit(): void {
    void this.run();
  }

  protected more(): void {
    this.scanning.set(true);
  }

  /** Cherche d'abord, puis relit sans arrêt ce qu'elle a trouvé, par lots. */
  protected async run(): Promise<void> {
    if (this.running) return;
    this.running = true;
    this.problem.set(null);
    try {
      for (let turn = 0; !this.gone; turn++) {
        if (this.scanning()) {
          await this.scan();
          this.scanning.set(false);
        } else {
          const known = ranked(this.cells());
          // Ce qui bouge ou ressemble à une mesure est relu à chaque fois ; le reste, à tour de rôle.
          const first = known.slice(0, BATCH / 2);
          const others = known.slice(BATCH / 2);
          const start = others.length ? (turn * BATCH) / 2 % others.length : 0;
          await this.read([...first, ...others.slice(start, start + BATCH / 2)].map((c) => c.key));
        }
        await new Promise((resolve) => setTimeout(resolve, PAUSE));
      }
    } catch (error) {
      if (!this.gone) this.problem.set(errorMessage(error));
    } finally {
      this.running = false;
    }
  }

  private async scan(): Promise<void> {
    const range = Array.from({ length: RANGE }, (_, i) => this.from + i).filter((address) => address <= 65535);
    for (const batch of batches([...range.map((a) => `input:${a}`), ...range.map((a) => `holding:${a}`)])) {
      if (this.gone) return;
      await this.read(batch);
      this.asked.update((count) => count + batch.length);
    }
    this.from += RANGE;
  }

  private async read(cells: string[]): Promise<void> {
    if (!cells.length) return;
    const answer = await firstValueFrom(this.http.post<{ silent: boolean; cells: MachineCell[] }>('/api/machines/cells', { way: this.way(), cells }));
    if (this.gone) return;
    if (answer.silent) {
      this.gone = true;
      this.silent.emit();
    } else this.cells.update((known) => follow(known, answer.cells));
  }

  private maybe(cell: MachineCell): string | null {
    const measure = this.words()?.measures.find((m) => m.code === cell.measure);
    if (!measure) return null;
    const signed = cell.word > 32767 ? cell.word - 65536 : cell.word;
    return t('Peut-être {{name}} : {{value}}', { name: measure.name.toLocaleLowerCase(), value: withUnit(numberText(signed / 10, 1), measure.units[0]) });
  }
}
