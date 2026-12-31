import { HttpClient, httpResource } from '@angular/common/http';
import { Component, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { errorMessage } from '@kiwibi/core/errors';
import { dateTime } from '@kiwibi/core/format';
import { latest } from '@kiwibi/core/latest';
import { Page } from '@kiwibi/core/models';
import { Toasts } from '@kiwibi/core/toasts';
import { mark, t } from '@kiwibi/core/translation';
import { Band } from '@kiwibi/shared/band';
import { Pager } from '@kiwibi/shared/pager';
import { TranslatePipe } from '@ngx-translate/core';
import { firstValueFrom } from 'rxjs';
import { NeedRow, QuestionTopic } from '../../core/models';

export const topics: Record<QuestionTopic, string> = {
  devices: mark('Appareils'), places: mark('Lieux'), measures: mark('Mesures'), events: mark('Événements'), alerts: mark('Alertes'),
  automations: mark('Automatismes'), photos: mark('Photos'), people: mark('Personnes'), account: mark('Compte'), weather: mark('Météo'),
  usage: mark('Usage de Kiwibi'), other: mark('Autre'),
};

/**
 * Ce que l'assistant de Kiwibi n'a pas su faire, faute d'outil : les besoins les plus demandés d'abord. Jamais la
 * question ni le client : une reformulation générale, écrite par l'assistant.
 */
@Component({
  imports: [Band, FormsModule, Pager, TranslatePipe],
  template: `
    <kiwibi-band [heading]="'Questions sans réponse' | translate" [home]="'Administration' | translate" />
    <div class="kb-content">
      <p class="text-secondary">
        {{ "Ce que l'assistant de Kiwibi n'a pas su faire faute d'outil, reformulé par lui sans nom ni client. Marquez un besoin traité quand l'outil existe : il revient s'il est encore demandé. Gardé 12 mois." | translate }}
      </p>
      <div class="d-flex flex-wrap align-items-end gap-3 mb-3">
        <div class="btn-group" role="group" [attr.aria-label]="'État' | translate">
          <input type="radio" class="btn-check" name="handled" id="open" [checked]="!handled()" (change)="choose(false)" />
          <label class="btn btn-outline-primary" for="open">{{ 'À traiter' | translate }}</label>
          <input type="radio" class="btn-check" name="handled" id="done" [checked]="handled()" (change)="choose(true)" />
          <label class="btn btn-outline-primary" for="done">{{ 'Traitées' | translate }}</label>
        </div>
        <div>
          <select id="topic" class="form-select" [attr.aria-label]="'Thème' | translate" [ngModel]="topic()" (ngModelChange)="topic.set($event); page.set(1)">
            <option value="">{{ 'Tous les thèmes' | translate }}</option>
            @for (code of codes; track code) {
              <option [value]="code">{{ topics[code] | translate }}</option>
            }
          </select>
        </div>
      </div>
      <section class="card" [attr.aria-label]="'Liste des besoins' | translate">
        @if (problem(); as message) {
          <div class="kb-alert m-3" role="alert"><i class="bi bi-exclamation-triangle" aria-hidden="true"></i>{{ message }}</div>
        }
        @if (list(); as found) {
          @if (found.items.length) {
            <div class="table-responsive">
              <table class="table table-striped kb-table">
                <thead>
                  <tr>
                    <th scope="col">{{ 'Besoin' | translate }}</th><th scope="col">{{ 'Thème' | translate }}</th><th scope="col">{{ 'Fois' | translate }}</th>
                    <th scope="col">{{ 'Dernière fois' | translate }}</th><th scope="col"><span class="visually-hidden">{{ 'Actions' | translate }}</span></th>
                  </tr>
                </thead>
                <tbody>
                  @for (n of found.items; track n.topic + n.language + n.source + n.need) {
                    <tr>
                      <td class="text-break">
                        {{ n.need }} <span class="badge text-bg-secondary ms-1">{{ n.language }}</span>
                        @if (n.source === 'administration') {
                          <span class="badge text-bg-info ms-1">{{ 'administration' | translate }}</span>
                        }
                      </td>
                      <td [attr.data-label]="'Thème' | translate">{{ topics[n.topic] | translate }}</td>
                      <td [attr.data-label]="'Fois' | translate">{{ n.count }}</td>
                      <td [attr.data-label]="'Dernière fois' | translate" class="text-nowrap">{{ dateTime(n.lastAt) }}</td>
                      <td class="text-end text-nowrap">
                        <button type="button" class="btn btn-plain btn-sm" [disabled]="busy()" (click)="mark(n)">
                          {{ handled() ? ('Rouvrir' | translate) : ('Marquer traité' | translate) }}
                        </button>
                      </td>
                    </tr>
                  }
                </tbody>
              </table>
            </div>
          } @else {
            <p class="card-body text-secondary mb-0">{{ handled() ? ('Aucun besoin traité.' | translate) : ('Aucune question sans réponse pour l’instant.' | translate) }}</p>
          }
          <kiwibi-pager [label]="'besoins' | translate" [current]="found.number" [total]="found.total" [size]="found.size" (choose)="page.set($event)" />
        } @else if (!problem()) {
          <p class="card-body text-secondary mb-0">{{ 'Chargement…' | translate }}</p>
        }
      </section>
    </div>
  `,
})
export class QuestionsPage {
  private readonly http = inject(HttpClient);
  private readonly toasts = inject(Toasts);
  protected readonly topics = topics;
  protected readonly codes = Object.keys(topics) as QuestionTopic[];
  protected readonly dateTime = dateTime;
  protected readonly page = signal(1);
  protected readonly handled = signal(false);
  protected readonly topic = signal<QuestionTopic | ''>('');
  protected readonly busy = signal(false);
  private readonly resource = httpResource<Page<NeedRow>>(() => ({
    url: '/api/questions',
    params: { page: this.page(), handled: this.handled(), ...(this.topic() ? { topic: this.topic() } : {}) },
  }));
  protected readonly list = latest(this.resource);
  protected readonly problem = computed(() => { const error = this.resource.error(); return error ? errorMessage(error) : null; });

  protected choose(handled: boolean): void {
    this.handled.set(handled);
    this.page.set(1);
  }

  protected async mark(need: NeedRow): Promise<void> {
    this.busy.set(true);
    try {
      await firstValueFrom(this.http.post('/api/questions/mark', { topic: need.topic, need: need.need, language: need.language, source: need.source, handled: !this.handled() }));
      this.toasts.success(this.handled() ? t('Besoin rouvert.') : t('Besoin marqué traité.'));
      this.resource.reload();
    } catch (error) {
      this.toasts.failure(errorMessage(error));
    } finally {
      this.busy.set(false);
    }
  }
}
