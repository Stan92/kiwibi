import { HttpClient, httpResource } from '@angular/common/http';
import { Component, computed, inject, signal } from '@angular/core';
import { TranslatePipe } from '@ngx-translate/core';
import { firstValueFrom } from 'rxjs';
import { t } from '../../core/translation';
import { DialogBase } from '../../shared/dialog-base';
import { DialogFrame } from '../../shared/dialog-frame';
import { BrokenUse, UseKind, usesOf } from './card-swap';

/** Ce qui suivra une ampoule remplacée, et celles qui peuvent prendre sa place. */
interface ElementSwap {
  uses: Partial<Record<UseKind, number>>;
  room: boolean;
  candidates: { id: string; name: string; uses: number; broken: BrokenUse[] }[];
}

/** Le temps de voir l'ampoule changer avant de la remettre comme avant. */
const blinkTime = 3000;

@Component({
  imports: [DialogFrame, TranslatePipe],
  template: `
    <kiwibi-dialog [heading]="title" [label]="'Remplacer' | translate" [busy]="busy()" [error]="error()" (save)="save()" (cancel)="close()">
      <h3 class="h6" id="swap-new">{{ 'Qui prend sa place ?' | translate }}</h3>
      <div class="d-grid gap-2 mb-3" role="group" aria-labelledby="swap-new">
        @for (one of candidates(); track one.id) {
          <button type="button" class="btn btn-plain text-start" [class.active]="one.id === chosen()" [attr.aria-pressed]="one.id === chosen()" (click)="picked.set(one.id)">
            <strong>{{ one.name }}</strong><br />
            <span class="small">{{ one.used }}</span>
          </button>
        }
      </div>
      @if (canBlink()) {
        <button type="button" class="btn btn-plain mb-3" [disabled]="blinking()" (click)="blink()">
          <i class="bi bi-lightning me-2" aria-hidden="true"></i>{{ 'Faire changer 3 secondes, pour vérifier' | translate }}
        </button>
      }
      <h3 class="h6">{{ 'Ce qui suivra' | translate }}</h3>
      <ul class="list-unstyled d-grid gap-2">
        @for (use of kept(); track use.icon) {
          <li><i class="bi me-2 text-secondary" [class]="use.icon" aria-hidden="true"></i>{{ use.text }}</li>
        } @empty {
          <li>{{ "Rien ne s'en sert encore" | translate }}</li>
        }
      </ul>
      @if (broken().length) {
        <h3 class="h6"><i class="bi bi-exclamation-triangle me-2" aria-hidden="true"></i>{{ 'Ce que le remplaçant ne sait pas faire' | translate }}</h3>
        <ul class="list-unstyled d-grid gap-2">
          @for (one of broken(); track $index) {
            <li><strong>{{ one.name ?? one.what }}</strong> — {{ one.what }} : {{ one.why }}</li>
          }
        </ul>
      }
      <p class="kb-well mb-0"><i class="bi bi-info-circle me-2" aria-hidden="true"></i>{{ "« {{name}} » reste dans la liste tant que la carte l'annonce : vous pourrez le retirer ensuite, par son menu." | translate: { name } }}</p>
    </kiwibi-dialog>
  `,
})
export class ElementSwapDialog extends DialogBase {
  device = '';
  element = '';
  name = '';
  /** Allumée ou éteinte, pour celles qui répondent. */
  states: Record<string, string | undefined> = {};
  /** Allume ou éteint une ampoule. Null : cette sorte n'a pas de quoi se montrer. */
  light: ((id: string, value: string) => Promise<unknown>) | null = null;
  /** La carte a pris le nom de l'ancienne. */
  renamed = false;

  private readonly http = inject(HttpClient);
  // Posés par la fenêtre après sa construction : lus à la première demande.
  private readonly swap = httpResource<ElementSwap>(() => this.address);
  protected readonly picked = signal<string | null>(null);
  protected readonly blinking = signal(false);

  protected readonly candidates = computed(() => (this.swap.hasValue() ? this.swap.value().candidates : []).map((one) => ({
    ...one,
    used: !one.uses ? t('Rien ne s\'en sert encore')
      : one.uses === 1 ? t('Sert déjà à 1 endroit') : t('Sert déjà à {{count}} endroits', { count: one.uses }),
  })));
  /** La moins utilisée est proposée d'abord : le serveur les range ainsi. */
  protected readonly chosen = computed(() => this.picked() ?? this.candidates()[0]?.id ?? null);
  protected readonly broken = computed(() => this.candidates().find((one) => one.id === this.chosen())?.broken ?? []);
  protected readonly canBlink = computed(() => !!this.light && !!this.states[this.chosen() ?? '']);
  protected readonly kept = computed(() => {
    if (!this.swap.hasValue()) return [];
    const { room, uses } = this.swap.value();
    return [...(room ? [{ icon: 'bi-house', text: t('Sa pièce') }] : []), ...usesOf(uses)];
  });

  protected get title(): string {
    return t('Remplacer « {{name}} »', { name: this.name });
  }

  private get address(): string {
    return `/api/devices/${encodeURIComponent(this.device)}/elements/${encodeURIComponent(this.element)}/replacement`;
  }

  /** Allumée si elle est éteinte, ou l'inverse, puis comme avant. */
  protected async blink(): Promise<void> {
    const id = this.chosen()!;
    const now = this.states[id]!;
    this.blinking.set(true);
    try {
      await this.light!(id, now === 'on' ? 'off' : 'on');
      await new Promise((resolve) => setTimeout(resolve, blinkTime));
      await this.light!(id, now);
    } finally {
      this.blinking.set(false);
    }
  }

  protected save(): Promise<void> {
    return this.run(async () => {
      const { renamed } = await firstValueFrom(this.http.post<{ renamed: boolean }>(this.address, { new: this.chosen() }));
      this.renamed = renamed;
    });
  }
}
