import { HttpClient } from '@angular/common/http';
import { Component, OnInit, inject, input, signal } from '@angular/core';
import { TranslatePipe } from '@ngx-translate/core';
import { firstValueFrom } from 'rxjs';
import { LiveLink } from '@kiwibi/core/live-link';
import { dateFormat } from '@kiwibi/core/locale';
import { mark } from '@kiwibi/core/translation';
import { CopyField } from '@kiwibi/shared/copy-field';

/** Une ligne du journal, telle que le bac à sable la lit dans Mosquitto. */
export interface JournalLine {
  at: string;
  kind: string;
  fromCard: boolean;
  text: string;
  /** Ce que Kiwibi refuse dans ce message, sinon null. */
  problem: string | null;
  /** Pour un contrat lu : mesures, événements, ordres. */
  counts: number[] | null;
}

interface MyCardView {
  id: string;
  key: string;
  code: string | null;
  journal: JournalLine[];
}

const kept = 40;
/** À la seconde : plusieurs messages arrivent dans la même minute. */
const clock = dateFormat({ hour: '2-digit', minute: '2-digit', second: '2-digit' });

const kinds: Record<string, string> = {
  contract: mark('Contrat'),
  status: mark('État'),
  telemetry: mark('Mesures'),
  event: mark('Événement'),
  photo: mark('Photo'),
  elements: mark('Éléments'),
  command: mark('Ordre de Kiwibi'),
  reply: mark('Réponse'),
  ack: mark('Accusé de Kiwibi'),
  unreadable: mark('Illisible'),
};

/**
 * « Ma carte » : un appareil sans carte virtuelle. Le visiteur y relie son propre programme (sa carte, ou un exemple
 * du SDK sur son ordinateur) et voit passer ce qu'il envoie, ce que Kiwibi lui répond, et ce que Kiwibi refuse.
 */
@Component({
  selector: 'kiwibi-my-card',
  imports: [TranslatePipe, CopyField],
  template: `
    <section class="card" aria-labelledby="my-card-title">
      <div class="card-header kb-head"><h2 class="h3 mb-0" id="my-card-title">{{ 'Ma carte' | translate }}</h2></div>
      <div class="card-body pt-0">
        <p>{{ "Pour les développeurs : reliez votre propre programme, une vraie carte ou un exemple du SDK (C++ pour ESP32, Python, .NET, MicroPython). Il apparaît dans Kiwibi comme « Ma carte », et vous voyez ici chaque message qui passe." | translate }}</p>
        @if (card(); as mine) {
          @if (mine.code; as code) {
            <kiwibi-copy fieldId="my-card-code" [label]="'Code de connexion' | translate" [value]="code" />
            <p class="form-text">{{ "Il contient l'adresse du serveur, l'identifiant et la clé : donnez-le au SDK tel quel." | translate }}</p>
          }
          <details class="mb-3">
            <summary>{{ 'Identifiant et clé séparés' | translate }}</summary>
            <div class="row g-3 mt-1">
              <div class="col-md-6"><kiwibi-copy fieldId="my-card-id" [label]="'Identifiant' | translate" [value]="mine.id" /></div>
              <div class="col-md-6"><kiwibi-copy fieldId="my-card-key" [label]="'Clé' | translate" [value]="mine.key" /></div>
            </div>
          </details>
          <p class="mb-3">
            <a href="https://github.com/Stan92/kiwibi-esp-idf" target="_blank" rel="noopener">
              <i class="bi bi-book me-1" aria-hidden="true"></i>{{ 'Le SDK et ses exemples' | translate }}
            </a>
          </p>

          <h3 class="h5">{{ 'Journal en direct' | translate }}</h3>
          @if (journal().length === 0) {
            <p class="text-secondary mb-0" role="status">{{ "Rien encore : dès que votre programme se relie, ses messages s'affichent ici." | translate }}</p>
          } @else {
            <ol class="kb-journal list-unstyled mb-0" aria-live="polite">
              @for (line of journal(); track $index) {
                <li [class.kb-journal-problem]="line.problem || line.kind === 'unreadable'">
                  <span class="kb-journal-time">{{ hour(line.at) }}</span>
                  <span class="kb-journal-kind">
                    <i class="bi" [class]="line.fromCard ? 'bi-arrow-up-right' : 'bi-arrow-down-left'"
                      [attr.title]="line.fromCard ? ('Envoyé par la carte' | translate) : ('Envoyé par Kiwibi' | translate)" aria-hidden="true"></i>
                    {{ kindOf(line.kind) | translate }}
                  </span>
                  <span class="kb-journal-text">
                    @if (line.kind === 'unreadable') {
                      {{ "Chiffré avec une autre clé, ou pas chiffré du tout : vérifiez l'identifiant et la clé recopiés dans le programme." | translate }}
                    } @else {
                      <code>{{ line.text }}</code>
                      @if (line.counts; as counts) {
                        <span class="d-block">{{ 'Mesures : {{measures}} · Événements : {{events}} · Ordres : {{orders}}' | translate: { measures: counts[0], events: counts[1], orders: counts[2] } }}</span>
                      }
                    }
                    @if (line.problem; as problem) {
                      <span class="d-block text-danger">{{ 'Refusé par Kiwibi : {{reason}}' | translate: { reason: problem } }}</span>
                    }
                  </span>
                </li>
              }
            </ol>
          }
        } @else if (failed()) {
          <p class="text-danger mb-0" role="alert">{{ "« Ma carte » n'a pas pu être lue. Rechargez la page." | translate }}</p>
        } @else {
          <p class="text-secondary mb-0" role="status">{{ 'Chargement…' | translate }}</p>
        }
      </div>
    </section>
  `,
})
export class MyCard implements OnInit {
  /** La liaison en direct de la page : les nouvelles lignes y arrivent. */
  readonly live = input.required<LiveLink>();

  private readonly http = inject(HttpClient);
  protected readonly card = signal<MyCardView | null>(null);
  protected readonly journal = signal<JournalLine[]>([]);
  protected readonly failed = signal(false);
  protected readonly hour = (at: string) => clock().format(new Date(at));
  protected readonly kindOf = (kind: string) => kinds[kind] ?? kind;

  ngOnInit(): void {
    this.live().on('journal', (line) => this.journal.update((lines) => [line as JournalLine, ...lines].slice(0, kept)));
    void this.load();
  }

  /** Relue aussi après une coupure de la liaison en direct : des lignes ont pu être manquées. */
  async load(): Promise<void> {
    try {
      const mine = await firstValueFrom(this.http.get<MyCardView>('/api/space/my-card'));
      this.card.set(mine);
      this.journal.set(mine.journal);
    } catch {
      this.failed.set(true);
    }
  }
}
