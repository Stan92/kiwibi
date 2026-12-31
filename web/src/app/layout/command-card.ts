import { TranslatePipe } from '@ngx-translate/core';
import { Component, ElementRef, computed, effect, inject, input, signal, untracked } from '@angular/core';
import { RouterLink } from '@angular/router';
import { Assistant, CommandProposal } from '../core/assistant';
import { Catalog, OrderParameter, valueText } from '../core/catalog';
import { elementKey } from '../core/elements';
import { errorMessage } from '../core/errors';
import { progress } from '../core/events';
import { dateTime } from '../core/format';
import { refreshOnChange } from '../core/refresh';
import { timetableText } from '../core/schedules';
import { durationText } from '../core/timed';
import { Session } from '../core/session';
import { Toasts } from '../core/toasts';
import { t } from '../core/translation';

const shown = (parameter: OrderParameter, value: string | undefined) =>
  value ? valueText(parameter, value) : parameter.kind === 'days' ? t('aucun jour') : t('vide');

/** Une commande préparée par l'assistant : elle ne part que si la personne appuie ici, et son sort y est suivi. */
@Component({
  selector: 'kiwibi-command',
  imports: [TranslatePipe, RouterLink],
  host: { class: 'kb-proposal', role: 'group', '[attr.aria-label]': 'groupLabel()' },
  template: `
    @let card = proposal();
    @let command = card.command;
    <p class="small text-secondary mb-1">
      <i class="bi me-1" [class]="command.automatic ? 'bi-lightning-charge' : 'bi-sliders'" aria-hidden="true"></i>{{ heading() }}
    </p>
    <p class="mb-1"><strong>{{ name() }}</strong></p>
    @for (value of values(); track value.name) {
      <p class="mb-1">
        {{ '{{name}} :' | translate: { name: value.name } }}
        @if (value.before) {
          <span class="text-secondary">{{ value.before }}</span><i class="bi bi-arrow-right mx-1" aria-hidden="true"></i>
          <span class="visually-hidden"> {{ 'devient' | translate }} </span>
        }
        <strong>{{ value.after }}</strong>
      </p>
    }
    @if (command.when; as when) {
      <p class="mb-1">{{ timetableText(when) }}</p>
    }
    @if (command.minutes; as minutes) {
      <p class="mb-1">
        <i class="bi bi-hourglass-split me-1" aria-hidden="true"></i>{{ 'Pendant' | translate }} <strong>{{ durationText(minutes) }}</strong>{{ ", puis Kiwibi remet la valeur d'avant." | translate }}
      </p>
    }
    @if (card.target === null) {
      <p class="text-secondary mb-0">{{ "Cet appareil n'existe plus." | translate }}</p>
    } @else {
      <p class="mb-1">{{ "Pour l'appareil « " | translate }}<a [routerLink]="['/devices', command.deviceId]">{{ card.target }}</a>{{ ' ».' | translate }}</p>
      @if (card.state === 'dismissed') {
        <p class="text-secondary mb-0">{{ 'Proposition écartée.' | translate }}</p>
      } @else if (card.state === 'accepted') {
        <p class="mb-0" role="status">{{ command.when ? text().scheduled : command.sent ? progress(command.sent) : text().sent }}</p>
      } @else if (command.expired) {
        <p class="text-secondary mb-0">{{ command.when ? text().past : text().old }}</p>
      } @else {
        @if (warning(); as text) {
          <p class="mb-1"><i class="bi bi-exclamation-triangle me-1" aria-hidden="true"></i>{{ text }}</p>
        }
        @if (command.when) {
          <p class="mb-1">
            {{ command.upcoming.length > 1 ? text().next : text().once }}&ngsp;
            @for (at of command.upcoming; track at; let last = $last) {
              <span class="text-nowrap">{{ dateTime(at) }}</span>{{ last ? '.' : ', ' }}
            }
          </p>
        } @else if (!command.online) {
          <p class="mb-1">{{ "Cet appareil est hors ligne : il ne peut rien recevoir pour l'instant." | translate }}</p>
        }
        @if (error(); as message) {
          <p class="kb-alert mb-2" role="alert">{{ message }}</p>
        }
        @if (session.canManage()) {
          <div class="d-flex flex-wrap gap-2 mt-2">
            <button type="button" class="btn btn-sm btn-primary" [disabled]="busy() || (!command.when && !command.online)" (click)="send()">{{ command.when ? text().schedule : text().send }}</button>
            <button type="button" class="btn btn-sm btn-plain" [disabled]="busy()" (click)="dismiss()">{{ 'Ignorer' | translate }}</button>
          </div>
        }
      }
    }
  `,
})
export class CommandCard {
  readonly proposal = input.required<CommandProposal>();

  private readonly assistant = inject(Assistant);
  private readonly catalog = inject(Catalog);
  private readonly toasts = inject(Toasts);
  private readonly element = inject<ElementRef<HTMLElement>>(ElementRef).nativeElement;
  protected readonly session = inject(Session);
  protected readonly progress = progress;
  protected readonly timetableText = timetableText;
  protected readonly dateTime = dateTime;

  /** Partie sans accord, elle n'est plus une proposition. */
  protected readonly durationText = durationText;
  protected readonly heading = computed(() => {
    const { command } = this.proposal();
    return command.when ? t('Commande à programmer') : command.automatic ? t('Commande envoyée automatiquement') : t('Commande proposée');
  });
  protected readonly groupLabel = computed(() => t('{{heading}} : {{title}}', { heading: this.heading(), title: this.name() }));
  protected readonly text = computed(() => ({
    scheduled: t('Commande programmée.'), sent: t('Commande envoyée.'),
    past: t('Cette date est passée : refaites votre demande.'), old: t('Cette fiche est trop ancienne : refaites votre demande.'),
    next: t('Prochaines fois :'), once: t('Elle partira le'), schedule: t('Programmer'), send: t('Envoyer'),
  }));
  protected readonly busy = signal(false);
  protected readonly error = signal<string | null>(null);

  private readonly order = computed(() => this.catalog.of(this.proposal().command.deviceId).order(this.proposal().command.type));
  protected readonly name = computed(() => {
    const { command, target } = this.proposal();
    // Un ordre à une ampoule : le titre du serveur la nomme, « Luminosité, Salon, Home » ; l'appareil est dit plus bas.
    if (command.data[elementKey]) return target && command.title.endsWith(`, ${target}`) ? command.title.slice(0, -target.length - 2) : command.title;
    return this.order()?.name ?? command.title;
  });
  protected readonly warning = computed(() => this.order()?.warning);
  /** « before » : la valeur en vigueur, si elle est connue et différente. Une fois la commande partie, elle ne veut plus rien dire ; écartée, elle garde son sens. */
  protected readonly values = computed(() => {
    const { state, command: { data, current, when } } = this.proposal();
    return (this.order()?.parameters ?? []).filter((p) => data[p.code] || current[p.code]).map((p) => ({
      name: p.name,
      after: shown(p, data[p.code]),
      // Programmée, elle remplacera la valeur de ce jour-là, pas celle de maintenant.
      before: (state === 'pending' || state === 'dismissed') && !when && p.code in current && current[p.code] !== (data[p.code] ?? '') ? shown(p, current[p.code]) : null,
    }));
  });
  private readonly finished = computed(() => {
    const sent = this.proposal().command.sent;
    return sent && ['done', 'failed', 'expired'].includes(sent.status) ? sent : null;
  });
  /** Envoyée d'ici, et pas encore annoncée : une fiche retrouvée dans l'historique ne s'annonce pas. */
  private awaited = false;

  constructor() {
    // La carte revient en ligne, ou répond : la fiche le montre. Une fois son sort connu, elle n'est plus relue.
    refreshOnChange(() => {
      const { state, command } = this.proposal();
      if (state === 'pending' ? !command.expired : state === 'accepted' && !command.when && !this.finished()) void this.refresh();
    }, 1000);
    effect(() => {
      const sent = this.finished();
      if (sent) untracked(() => this.announce(sent));
    });
  }

  protected async send(): Promise<void> {
    this.awaited = true;
    if (!(await this.run(() => this.assistant.accept(this.proposal().id)))) this.awaited = false;
  }

  protected dismiss(): Promise<boolean> {
    return this.run(() => this.assistant.dismiss(this.proposal().id));
  }

  private announce(sent: NonNullable<CommandProposal['command']['sent']>): void {
    if (!this.awaited) return;
    this.awaited = false;
    // Sous les yeux, la fiche le dit déjà : le message ne sert que si le volet a été refermé entre-temps.
    if (!this.element.closest('[inert]')) return;
    const title = this.proposal().command.title;
    if (sent.status === 'done') this.toasts.success(title);
    else this.toasts.failure(t('{{title}} : {{status}}', { title, status: progress(sent) }));
  }

  /** Manquée, la lecture sera refaite au prochain changement. */
  private refresh(): Promise<void> {
    return this.assistant.refresh(this.proposal().id).catch(() => undefined);
  }

  private async run(action: () => Promise<unknown>): Promise<boolean> {
    this.busy.set(true);
    this.error.set(null);
    try {
      await action();
      return true;
    } catch (error) {
      this.error.set(errorMessage(error));
      await this.refresh();   // déjà servie, trop ancienne, hors ligne : la fiche dit pourquoi
      return false;
    } finally {
      this.busy.set(false);
    }
  }
}
