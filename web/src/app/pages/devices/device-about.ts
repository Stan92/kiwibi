import { HttpClient } from '@angular/common/http';
import { Component, computed, inject, input, linkedSignal, output, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { firstValueFrom } from 'rxjs';
import { Catalog, aboutName, closedName } from '../../core/catalog';
import { aiKeyName, aiKeys } from '../../core/elements';
import { errorMessage } from '../../core/errors';
import { Device } from '../../core/models';
import { Toasts } from '../../core/toasts';
import { t } from '../../core/translation';
import { TranslatePipe } from '@ngx-translate/core';

/** Une description à lire ou à écrire : celle de la carte, et celle que Kiwibi montre à sa place. */
/** Ce que le formulaire tire de l'appareil et du contrat. */
interface Stored {
  abouts: Device['abouts'];
  aboutAccepted: string | null;
  closed: string[];
  print: string | null;
}

interface Line {
  key: string;
  name: string;
  card: string | null;
  /** La carte a changé son texte depuis qu'un administrateur a écrit le sien. */
  changed: boolean;
}

/** Le plus long texte accepté par le serveur. */
const maxLength = 120;

/**
 * La rubrique « Description » d'un appareil, pour les administrateurs : ce que la carte dit de ses mesures, événements
 * et ordres, les textes que Kiwibi montre à leur place, et ce que l'assistant peut en lire.
 */
@Component({
  selector: 'kiwibi-device-about',
  imports: [FormsModule, TranslatePipe],
  template: `
    <form class="kb-about-form" (ngSubmit)="save()">
      @if (!device().forAssistant) {
        <p class="kb-well">{{ "L'assistant ne voit pas du tout cet appareil : ces choix ne serviront que s'il lui est ouvert, dans « Modifier »." | translate }}</p>
      }
      @if (lines().length) {
        <section class="card" aria-labelledby="about-texts">
          <div class="card-body">
            <h2 class="h3" id="about-texts">{{ 'Descriptions' | translate }}</h2>
            <p class="text-secondary">
              {{ "Celles de la carte sont écrites par l'auteur de son programme, pas par Kiwibi. Les vôtres les remplacent partout dans Kiwibi, et l'assistant les lit sans autre accord." | translate }}
            </p>
            <ul class="kb-about-lines">
              @for (line of lines(); track line.key) {
                <li>
                  <label class="form-label fw-semibold" [for]="'about-' + $index">{{ line.name }}</label>
                  @if (line.changed) {
                    <span class="badge text-bg-warning ms-2">{{ 'La carte a changé son texte' | translate }}</span>
                  }
                  <p class="small text-secondary mb-1" [id]="'about-card-' + $index">
                    @if (line.card) {
                      {{ 'Texte de la carte : « {{card}} »' | translate: { card: line.card } }}
                    } @else {
                      {{ "La carte n'en donne pas." | translate }}
                    }
                  </p>
                  <div class="kb-about-row">
                    <input
                      class="form-control" [id]="'about-' + $index" [name]="'about-' + $index" [maxlength]="maxLength"
                      [ngModel]="texts()[line.key] ?? ''" (ngModelChange)="write(line.key, $event)"
                      [attr.aria-describedby]="'about-card-' + $index" [attr.placeholder]="line.card ? ('Texte de la carte' | translate) : ('Aucun texte' | translate)"
                    />
                    @if (texts()[line.key]) {
                      <button type="button" class="btn btn-outline-secondary text-nowrap" (click)="write(line.key, '')">
                        @if (line.card) { {{ 'Reprendre le texte de la carte' | translate }} } @else { {{ 'Effacer' | translate }} }
                      </button>
                    }
                  </div>
                </li>
              }
            </ul>
            @if (cardRead().length) {
              <p class="text-secondary mt-3 mb-2">
                {{ "Lisez les textes de la carte avant de les donner à l'assistant : l'un d'eux pourrait contenir une consigne destinée à l'IA." | translate }}
              </p>
              <div class="form-check">
                <input id="about-accept" name="about-accept" type="checkbox" class="form-check-input" [ngModel]="accepted()" (ngModelChange)="accepted.set($event)" aria-describedby="about-accept-help" />
                <label class="form-check-label" for="about-accept">{{ "Donner les textes de la carte à l'assistant" | translate }}</label>
                <div class="form-text" id="about-accept-help">{{ 'Si la carte en change un, il faudra de nouveau votre accord.' | translate }}</div>
              </div>
            }
          </div>
        </section>
      }
      @if (secrets().length) {
        <section class="card" aria-labelledby="about-secrets">
          <div class="card-body">
            <h2 class="h3" id="about-secrets">{{ 'Données confidentielles' | translate }}</h2>
            <p class="text-secondary">
              {{ "Cochées, l'assistant et le bulletin ne les lisent pas. Vous les voyez toujours dans Kiwibi." | translate }}
            </p>
            @for (secret of secrets(); track secret.key) {
              <div class="form-check">
                <input
                  [id]="'ai-' + secret.key.replace('#', '-')" [name]="'ai-' + $index" type="checkbox" class="form-check-input"
                  [checked]="closed().has(secret.key)" (change)="toggle(secret.key)"
                />
                <label class="form-check-label" [for]="'ai-' + secret.key.replace('#', '-')">{{ 'Garder « {{name}} » pour moi' | translate: { name: secret.name } }}</label>
              </div>
            }
          </div>
        </section>
      }
      @if (error(); as message) {
        <div class="kb-alert" role="alert"><i class="bi bi-exclamation-triangle" aria-hidden="true"></i>{{ message }}</div>
      }
      <div><button type="submit" class="btn btn-primary" [disabled]="busy()">{{ 'Enregistrer' | translate }}</button></div>
    </form>
  `,
})
export class DeviceAbout {
  readonly device = input.required<Device>();
  /** Enregistré : la page relit l'appareil. */
  readonly saved = output<void>();

  private readonly http = inject(HttpClient);
  private readonly catalog = inject(Catalog);
  private readonly toasts = inject(Toasts);
  protected readonly maxLength = maxLength;

  private readonly contract = computed(() => this.catalog.contractOf(this.device().id));
  private readonly words = computed(() => this.catalog.of(this.device().id));
  protected readonly lines = computed<Line[]>(() => {
    const contract = this.contract();
    const { abouts } = this.device();
    return (contract?.describable ?? []).map((key) => {
      const card = contract?.about[key] ?? null;
      const origin = contract?.aboutOrigin[key] ?? null;
      return { key, name: aboutName(key, this.words()), card, changed: !!abouts[key] && abouts[key].card !== origin };
    });
  });
  protected readonly secrets = computed(() => {
    const kinds = this.contract()?.kinds ?? [];
    const elements = kinds.length ? [aiKeys.names, aiKeys.states] : [];
    return [...new Set([...elements, ...(this.contract()?.confidential ?? []), ...this.device().closed])]
      .map((key) => ({ key, name: aiKeyName(key, kinds) ?? closedName(key, this.words()) }));
  });

  /**
   * Ce qui vient du serveur : le formulaire ne repart de là que s'il change (enregistré, ou nouveau contrat). Les valeurs
   * ci-dessous ne lisent que lui : Angular suit aussi ce que lit le calcul d'un linkedSignal, et l'appareil est relu à
   * chaque mesure reçue ; ce qu'on est en train d'écrire serait effacé.
   */
  private readonly stored = computed(() => {
    const { contractAt, abouts, aboutAccepted, closed } = this.device();
    return JSON.stringify({ contractAt, abouts, aboutAccepted, closed, print: this.contract()?.aboutPrint ?? null });
  });
  private static read(stored: string): Stored {
    return JSON.parse(stored) as Stored;
  }
  protected readonly texts = linkedSignal<string, Record<string, string>>({
    source: this.stored,
    computation: (stored) => Object.fromEntries(Object.entries(DeviceAbout.read(stored).abouts).map(([key, about]) => [key, about.text])),
  });
  protected readonly closed = linkedSignal({ source: this.stored, computation: (stored) => new Set(DeviceAbout.read(stored).closed) });
  protected readonly accepted = linkedSignal({
    source: this.stored,
    computation: (stored) => {
      const { aboutAccepted, print } = DeviceAbout.read(stored);
      return !!aboutAccepted && aboutAccepted === print;
    },
  });
  /** Les textes de la carte que l'assistant lirait : ceux qu'aucun texte de Kiwibi ne remplace. */
  protected readonly cardRead = computed(() => this.lines().filter((line) => line.card && !this.texts()[line.key]?.trim()));

  protected readonly busy = signal(false);
  protected readonly error = signal<string | null>(null);

  protected write(key: string, text: string): void {
    this.texts.update((texts) => ({ ...texts, [key]: text }));
  }

  protected toggle(key: string): void {
    const next = new Set(this.closed());
    if (!next.delete(key)) next.add(key);
    this.closed.set(next);
  }

  protected async save(): Promise<void> {
    if (this.busy()) return;
    this.busy.set(true);
    this.error.set(null);
    try {
      const texts = Object.fromEntries(this.lines().map((line) => [line.key, this.texts()[line.key]?.trim() ?? '']));
      await firstValueFrom(this.http.put(`/api/devices/${encodeURIComponent(this.device().id)}/ai`, {
        contractAt: this.device().contractAt, about: this.accepted(), closed: [...this.closed()], texts,
      }));
      this.toasts.success(t('Description enregistrée.'));
      this.saved.emit();
    } catch (error) {
      this.error.set(errorMessage(error));
    } finally {
      this.busy.set(false);
    }
  }
}
