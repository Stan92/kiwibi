import { HttpClient, httpResource } from '@angular/common/http';
import { Component, computed, effect, inject, input, output, signal, untracked } from '@angular/core';
import { RouterLink } from '@angular/router';
import { TranslatePipe } from '@ngx-translate/core';
import { firstValueFrom } from 'rxjs';
import { Catalog, valueText } from '../../core/catalog';
import { errorMessage } from '../../core/errors';
import { latest } from '../../core/latest';
import { Device, DeviceKey } from '../../core/models';
import { reloader } from '../../core/refresh';
import { SceneLine, SceneStep } from '../../core/scenes';
import { Toasts } from '../../core/toasts';
import { t } from '../../core/translation';
import { DialogBase } from '../../shared/dialog-base';
import { DialogFrame } from '../../shared/dialog-frame';

export type UseKind = 'rule' | 'scenario' | 'schedule' | 'scene' | 'favorite' | 'wall' | 'pass';

/** Ce qui ne marchera plus. « name » est null pour un favori. */
export interface BrokenUse {
  kind: UseKind;
  id: string;
  name: string | null;
  what: string;
  why: string;
}

/** Le remplacement d'une carte, vu par le serveur. */
export interface CardSwap {
  uses: Partial<Record<UseKind, number>>;
  /** Null : aucun remplacement en cours. */
  at: string | null;
  /** La nouvelle carte est venue et s'est décrite. */
  ready: boolean;
  broken: BrokenUse[];
  settings: SceneStep[];
}

const icons: Record<UseKind, string> = {
  rule: 'bi-bell', scenario: 'bi-diagram-3', schedule: 'bi-clock', scene: 'bi-stars', favorite: 'bi-star', wall: 'bi-tablet-landscape', pass: 'bi-person-badge',
};

/** Ce qui se sert de l'appareil, compté : « 2 alertes ». */
export function usesOf(uses: CardSwap['uses']): { icon: string; text: string }[] {
  const words = (kind: UseKind, count: number): string => {
    const one = count === 1;
    switch (kind) {
      case 'rule': return one ? t('1 alerte') : t('{{count}} alertes', { count });
      case 'scenario': return one ? t('1 scénario') : t('{{count}} scénarios', { count });
      case 'schedule': return one ? t('1 commande programmée') : t('{{count}} commandes programmées', { count });
      case 'scene': return one ? t('1 ambiance') : t('{{count}} ambiances', { count });
      case 'favorite': return one ? t('1 favori') : t('{{count}} favoris', { count });
      case 'wall': return one ? t('1 écran mural') : t('{{count}} écrans muraux', { count });
      case 'pass': return one ? t('1 accès de passage') : t('{{count}} accès de passage', { count });
    }
  };
  return (Object.keys(icons) as UseKind[]).flatMap((kind) => (uses[kind] ? [{ icon: icons[kind], text: words(kind, uses[kind]) }] : []));
}

/** Avant de remplacer : ce qui est gardé, et ce que devient l'ancienne carte. */
@Component({
  imports: [DialogFrame, TranslatePipe],
  template: `
    <kiwibi-dialog [heading]="'Remplacer la carte' | translate" [label]="'Continuer' | translate" [busy]="busy()" [error]="error()" (save)="save()" (cancel)="close()">
      <p>{{ "La nouvelle carte prend la place de l'ancienne sous le nom « {{name}} »." | translate: { name: device.name } }}</p>
      <h3 class="h6">{{ 'Ce qui est gardé' | translate }}</h3>
      <ul class="list-unstyled d-grid gap-2">
        <li><i class="bi bi-graph-up me-2 text-secondary" aria-hidden="true"></i>{{ 'Son nom, sa pièce, ses mesures et son journal' | translate }}</li>
        @for (use of kept(); track use.icon) {
          <li><i class="bi me-2 text-secondary" [class]="use.icon" aria-hidden="true"></i>{{ use.text }}</li>
        }
      </ul>
      <p class="kb-well mb-0"><i class="bi bi-info-circle me-2" aria-hidden="true"></i>{{ "L'ancienne carte ne pourra plus se connecter, même réparée." | translate }}</p>
    </kiwibi-dialog>
  `,
})
export class CardSwapDialog extends DialogBase {
  device!: Device;
  key: DeviceKey | null = null;

  private readonly http = inject(HttpClient);
  // L'appareil est posé par la fenêtre après sa construction : lu à la première demande.
  private readonly swap = httpResource<CardSwap>(() => `/api/devices/${encodeURIComponent(this.device.id)}/replacement`);
  protected readonly kept = computed(() => (this.swap.hasValue() ? usesOf(this.swap.value().uses) : []));

  protected save(): Promise<void> {
    return this.run(async () => {
      this.key = await firstValueFrom(this.http.post<DeviceKey>(`/api/devices/${this.device.id}/replacement`, null));
    });
  }
}

/** Après : la carte attendue, puis ce qu'elle ne sait pas faire et les réglages à remettre. Reste jusqu'à ce qu'on le ferme. */
@Component({
  selector: 'kiwibi-card-swap',
  imports: [RouterLink, TranslatePipe],
  template: `
    @if (swap(); as s) {
      @if (s.at) {
        <section class="card" [attr.aria-label]="'Carte remplacée' | translate">
          <div class="card-body d-grid gap-3">
            @if (!s.ready) {
              <div role="status">
                <h2 class="h5 mb-1"><i class="bi bi-hourglass-split me-2" aria-hidden="true"></i>{{ 'Kiwibi attend la nouvelle carte' | translate }}</h2>
                <p class="mb-0">{{ 'Collez le code de connexion dans sa page de réglages, rubrique « Kiwibi ». Vous pouvez quitter cette page : le résultat vous attendra ici.' | translate }}</p>
              </div>
              <div><button type="button" class="btn btn-plain" (click)="again.emit()"><i class="bi bi-key me-2" aria-hidden="true"></i>{{ 'Refaire un code' | translate }}</button></div>
            } @else {
              <div role="status">
                @if (s.broken.length) {
                  <h2 class="h5 mb-1"><i class="bi bi-exclamation-triangle kb-off me-2" aria-hidden="true"></i>{{ 'La nouvelle carte ne sait pas tout faire' | translate }}</h2>
                  <p class="mb-0">{{ "Kiwibi n'a rien supprimé ni modifié. Voici ce qui est à revoir." | translate }}</p>
                } @else {
                  <h2 class="h5 mb-1"><i class="bi bi-check-circle me-2" aria-hidden="true"></i>{{ 'La nouvelle carte est reliée' | translate }}</h2>
                  <p class="mb-0">{{ 'Tout continue comme avant.' | translate }}</p>
                }
              </div>
              @if (s.broken.length) {
                <ul class="list-unstyled d-grid gap-3 mb-0">
                  @for (one of broken(); track $index) {
                    <li class="d-flex align-items-center gap-3">
                      <i class="bi text-secondary" [class]="one.icon" aria-hidden="true"></i>
                      <span class="flex-grow-1 kb-shrink"><strong>{{ one.title }}</strong><br />{{ one.what }} — {{ one.why }}</span>
                      <a class="btn btn-plain" [routerLink]="one.link" [queryParams]="one.params" [attr.aria-label]="one.label">{{ 'Ouvrir' | translate }}</a>
                    </li>
                  }
                </ul>
              }
              @if (settings().length) {
                <div>
                  <h3 class="h6 mb-1">{{ "Remettre les réglages de l'ancienne ?" | translate }}</h3>
                  <p class="mb-2">{{ 'La nouvelle carte a encore les siens.' | translate }}</p>
                  <ul class="list-unstyled d-grid gap-1 mb-3">
                    @for (one of settings(); track one.name) {
                      <li class="d-flex justify-content-between gap-3"><span>{{ one.name }}</span><strong>{{ one.value }}</strong></li>
                    }
                  </ul>
                  <button type="button" class="btn btn-primary" [disabled]="busy() || !device().online" (click)="restore()">{{ 'Remettre ces réglages' | translate }}</button>
                </div>
              }
              @if (problem(); as text) {
                <p class="kb-problem mb-0" role="alert">{{ text }}</p>
              }
              <div><button type="button" class="btn btn-plain" [disabled]="busy()" (click)="dismiss()">@if (settings().length) {{{ 'Garder ainsi et fermer' | translate }}} @else {{{ "J'ai compris" | translate }}}</button></div>
            }
          </div>
        </section>
      }
    }
  `,
})
export class CardSwapPanel {
  readonly device = input.required<Device>();
  /** Un nouveau code est demandé : le précédent a été perdu. */
  readonly again = output<void>();
  /** Le remplacement est refermé. */
  readonly closed = output<void>();

  private readonly http = inject(HttpClient);
  private readonly toasts = inject(Toasts);
  private readonly catalog = inject(Catalog);
  /** L'adresse à part, comme pour « Pourquoi hors ligne ? » : l'appareil est un nouvel objet à chaque relecture. */
  private readonly address = computed(() => `/api/devices/${encodeURIComponent(this.device().id)}/replacement`);
  private readonly resource = httpResource<CardSwap>(() => this.address());
  private readonly reload = reloader(this.resource);
  protected readonly swap = latest(this.resource, this.address);
  protected readonly busy = signal(false);
  protected readonly problem = signal('');

  protected readonly broken = computed(() => (this.swap()?.broken ?? []).map((one) => {
    const id = this.device().id;
    const name = one.name ?? '';
    const [title, link, params] = ({
      rule: [name, ['/devices', id], { tab: 'alerts' }],
      scenario: [name, ['/automations', one.id], null],
      schedule: [t('Commande programmée'), ['/devices', id], { tab: 'automations' }],
      scene: [name, ['/dashboard'], null],
      favorite: [t('Un favori'), ['/dashboard'], null],
      wall: [name, ['/walls', one.id], null],
      pass: [name, ['/users'], { tab: 'passes' }],
    } satisfies Record<UseKind, [string, string[], Record<string, string> | null]>)[one.kind];
    return { icon: icons[one.kind], title, link, params, what: one.what, why: one.why, label: t('Ouvrir « {{name}} »', { name: title }) };
  }));

  protected readonly settings = computed(() => {
    const words = this.catalog.of(this.device().id);
    return (this.swap()?.settings ?? []).flatMap((step) => {
      const order = words.order(step.type);
      return order ? [{ name: order.name, value: order.parameters.map((p) => valueText(p, step.data[p.code] ?? '')).join(', ') }] : [];
    });
  });

  constructor() {
    effect(() => {
      this.device();
      untracked(() => this.reload());
    });
  }

  protected restore(): Promise<void> {
    return this.act(async () => {
      const lines = await firstValueFrom(this.http.post<SceneLine[]>(`${this.address()}/settings`, null));
      const refused = lines.find((line) => line.error);
      if (refused) this.problem.set(refused.error!);
      else this.toasts.success(t('Réglages envoyés à la carte'));
      this.reload();
    });
  }

  protected dismiss(): Promise<void> {
    return this.act(async () => {
      await firstValueFrom(this.http.delete(this.address()));
      this.closed.emit();
    });
  }

  private async act(work: () => Promise<void>): Promise<void> {
    this.busy.set(true);
    this.problem.set('');
    try {
      await work();
    } catch (error) {
      this.problem.set(errorMessage(error));
    } finally {
      this.busy.set(false);
    }
  }
}
