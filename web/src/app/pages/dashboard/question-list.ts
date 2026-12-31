import { httpResource } from '@angular/common/http';
import { Component, computed, inject } from '@angular/core';
import { RouterLink } from '@angular/router';
import { TranslatePipe } from '@ngx-translate/core';
import { Clock } from '../../core/clock';
import { latest } from '../../core/latest';
import { Question, askedText } from '../../core/questions';
import { refreshOnChange, reloader } from '../../core/refresh';
import { Session } from '../../core/session';
import { askIcon } from '../../core/scenarios';

/** Les questions qui attendent une réponse de cette personne, en haut de l'accueil. Rien s'il n'y en a pas. */
@Component({
  selector: 'kiwibi-questions',
  imports: [RouterLink, TranslatePipe],
  template: `
    @if (rows().length) {
      <section class="card mb-0" [attr.aria-label]="'Kiwibi vous demande' | translate">
        <ul class="kb-rows">
          @for (row of rows(); track row.id) {
            <li>
              <i class="bi kb-step tell" [class]="askIcon" aria-hidden="true"></i>
              <div class="what"><strong class="text-break">{{ row.text }}</strong><div class="small text-break">{{ row.detail }}</div></div>
              <a class="btn btn-primary" [routerLink]="['/questions', row.id]" [attr.aria-label]="'Répondre : {{text}}' | translate: { text: row.text }">{{ 'Répondre' | translate }}</a>
            </li>
          }
        </ul>
      </section>
    }
  `,
  host: { '[hidden]': '!rows().length' },
})
export class QuestionList {
  private readonly session = inject(Session);
  private readonly clock = inject(Clock);
  // Elles s'adressent aux personnes de la maison, pas à un collaborateur de Kiwibi.
  private readonly resource = httpResource<Question[]>(() => (this.session.profile() && !this.session.assistance?.() ? '/api/questions' : undefined));
  private readonly all = latest(this.resource, this.session.profile);
  protected readonly askIcon = askIcon;
  protected readonly rows = computed(() => (this.all() ?? []).filter((one) => Date.parse(one.expiresAt) > this.clock.now())
    .map((one) => ({ id: one.id, text: one.text, detail: askedText(one, this.clock.now()) })));

  constructor() {
    refreshOnChange(reloader(this.resource), 1000);
  }
}
