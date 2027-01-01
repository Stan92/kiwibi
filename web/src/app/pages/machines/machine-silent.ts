import { HttpClient } from '@angular/common/http';
import { Component, DestroyRef, computed, inject, input, output, signal } from '@angular/core';
import { TranslatePipe } from '@ngx-translate/core';
import { firstValueFrom } from 'rxjs';
import { errorMessage } from '../../core/errors';
import { MachineWay } from '../../core/machines';
import { t } from '../../core/translation';

/** Les liaisons que l'on rencontre, la plus courante d'abord. */
const LINKS = [[9600, 'N'], [9600, 'E'], [19200, 'E'], [19200, 'N'], [4800, 'N'], [2400, 'N'], [38400, 'N'], [115200, 'N']] as const;

/** Une machine qui se tait : quoi vérifier, et chercher son adresse et sa vitesse à sa place. */
@Component({
  selector: 'kiwibi-machine-silent',
  host: { class: 'd-grid gap-3' },
  imports: [TranslatePipe],
  template: `
    <div class="kb-alert" role="alert">
      <i class="bi bi-exclamation-triangle" aria-hidden="true"></i>
      <span><strong>{{ 'La machine ne répond pas.' | translate }}</strong> {{ 'Le boîtier est en ligne, et lui a posé la question.' | translate }}</span>
    </div>
    <section class="card mb-0">
      <div class="card-body d-grid gap-3">
        <h2 class="h3 mb-0">{{ 'À vérifier, dans cet ordre' | translate }}</h2>
        <ol class="mb-0 ps-4 d-grid gap-2">
          <li>{{ 'La machine est-elle allumée ?' | translate }}</li>
          @if (wired()) {
            <li>{{ 'Inversez les deux fils A et B : les marques ne les nomment pas toutes pareil.' | translate }}</li>
            <li>{{ 'Son adresse et sa vitesse sont-elles celles de la notice ?' | translate }}</li>
          } @else {
            <li>{{ 'Est-elle reliée au même réseau que le boîtier ?' | translate }}</li>
            <li>{{ 'Son adresse est-elle celle de la notice ?' | translate }}</li>
          }
        </ol>
        <div class="d-flex flex-wrap gap-2">
          <button type="button" class="btn btn-primary" [disabled]="searching()" (click)="again.emit()">{{ 'Réessayer' | translate }}</button>
          @if (searching()) { <button type="button" class="btn btn-plain" (click)="stop()">{{ 'Arrêter' | translate }}</button> }
          @else {
            <button type="button" class="btn btn-plain" (click)="find()">
              <i class="bi bi-search me-2" aria-hidden="true"></i>{{ wired() ? ('Chercher son adresse et sa vitesse' | translate) : ('Chercher son adresse' | translate) }}
            </button>
          }
        </div>
        <p class="mb-0 small" role="status">{{ said() }}</p>
        @if (found().length) {
          <div class="kb-choices">
            @for (one of found(); track $index) {
              <button type="button" (click)="use.emit(one)">
                <span class="kb-kind gateway"><i class="bi bi-check-lg" aria-hidden="true"></i></span>
                <span><strong>{{ 'Adresse {{unit}}' | translate: { unit: one.unit } }}</strong>
                  @if (wired()) { <span class="detail">{{ 'Vitesse {{speed}}' | translate: { speed: one.speed } }}</span> }</span>
              </button>
            }
          </div>
        }
      </div>
    </section>
  `,
})
export class MachineSilent {
  readonly way = input.required<MachineWay>();
  readonly wired = input.required<boolean>();
  readonly again = output<void>();
  /** La liaison trouvée. */
  readonly use = output<MachineWay>();

  private readonly http = inject(HttpClient);
  protected readonly searching = signal(false);
  protected readonly found = signal<MachineWay[]>([]);
  private readonly note = signal('');
  private readonly now = signal<MachineWay | null>(null);
  protected readonly said = computed(() => {
    const now = this.now();
    if (!this.searching() || !now) return this.note();
    return this.wired() ? t("Recherche à partir de l'adresse {{unit}}, à la vitesse {{speed}}…", { unit: now.unit, speed: now.speed })
      : t("Recherche à partir de l'adresse {{unit}}…", { unit: now.unit });
  });
  private gone = false;

  constructor() {
    inject(DestroyRef).onDestroy(() => (this.gone = true));
  }

  protected stop(): void {
    this.searching.set(false);
    this.note.set(t('Recherche arrêtée.'));
  }

  /** Les dix premières adresses à chaque vitesse, où presque toutes les machines se trouvent ; puis toutes les autres. */
  protected async find(): Promise<void> {
    this.searching.set(true);
    this.found.set([]);
    const links = this.wired() ? LINKS.map(([speed, parity]) => ({ ...this.way(), speed, parity, stopBits: 1 })) : [this.way()];
    const tries = [...links.map((link) => ({ link, all: false })), ...links.slice(0, 2).map((link) => ({ link, all: true }))];
    try {
      for (const { link, all } of tries) {
        for (let unit: number | null = all ? 11 : 1; unit !== null;) {
          if (!this.searching() || this.gone) return;
          const way: MachineWay = { ...link, unit };
          this.now.set(way);
          const answer: { units: number[]; next: number | null } = await firstValueFrom(this.http.post<{ units: number[]; next: number | null }>('/api/machines/find', { way }));
          if (answer.units.length) {
            this.found.set(answer.units.map((one) => ({ ...link, unit: one })));
            this.note.set(t('Trouvée.'));
            return;
          }
          unit = all ? answer.next : null;
        }
      }
      this.note.set(t("Aucune machine n'a répondu. Vérifiez les fils et l'alimentation."));
    } catch (error) {
      this.note.set(errorMessage(error));
    } finally {
      this.searching.set(false);
    }
  }
}
