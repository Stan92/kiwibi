import { httpResource } from '@angular/common/http';
import { Component, computed, inject, input, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { TranslatePipe } from '@ngx-translate/core';
import { Assistant } from '../../core/assistant';
import { latest } from '../../core/latest';
import { Page } from '../../core/models';
import { refreshOnChange, reloader } from '../../core/refresh';
import { RunStory, runStory } from '../../core/scenario-runs';
import { Names, ScenarioRun } from '../../core/scenarios';
import { t } from '../../core/translation';
import { Pager } from '../../shared/pager';
import { Trail, markIcons } from './trail';

/** « Ce qui s'est passé » : une phrase par départ, ou par fois où il a été retenu ; le détail en la touchant. */
@Component({
  selector: 'kiwibi-scenario-runs',
  imports: [Pager, RouterLink, Trail, TranslatePipe],
  template: `
    @if (page(); as found) {
      <section class="card" aria-labelledby="runs-title">
        <div class="card-header kb-head"><h2 class="h3 mb-0" id="runs-title">{{ "Ce qui s'est passé" | translate }}</h2></div>
        @if (found.total) {
          <ul class="kb-story">
            @for (row of rows(); track row.key) {
              <li>
                <button type="button" [attr.aria-expanded]="opened() === row.key" (click)="opened.set(opened() === row.key ? null : row.key)">
                  <i class="bi kb-mark" [class]="row.story.mark + ' ' + row.icon" aria-hidden="true"></i>
                  <span class="what"><strong>{{ row.story.title }}</strong><small>{{ row.story.when }}</small></span>
                  <i class="bi" [class]="opened() === row.key ? 'bi-chevron-up' : 'bi-chevron-down'" aria-hidden="true"></i>
                </button>
                @if (opened() === row.key) {
                  <div class="detail">
                    <kiwibi-trail [items]="row.story.items" />
                    @if (place() || row.offline || row.question) {
                      <div class="d-flex flex-wrap gap-2">
                        @if (place(); as site) {
                          <a class="btn btn-plain" routerLink="/moments" [queryParams]="{ place: site, at: row.at }"><i class="bi bi-clock-history me-1" aria-hidden="true"></i>{{ 'Revoir ce moment' | translate }}</a>
                        }
                        @if (row.offline; as device) {
                          <a class="btn btn-plain" [routerLink]="['/devices', device]"><i class="bi bi-wifi-off me-1" aria-hidden="true"></i>{{ 'Pourquoi hors ligne ?' | translate }}</a>
                        }
                        @if (row.question; as question) {
                          <button type="button" class="btn btn-plain" [disabled]="assistant.busy()" (click)="assistant.want(question)"><i class="bi bi-stars me-1" aria-hidden="true"></i>{{ 'Demander à Kiwa' | translate }}</button>
                        }
                      </div>
                    }
                  </div>
                }
              </li>
            }
          </ul>
          <kiwibi-pager [label]="'départs' | translate" [current]="found.number" [total]="found.total" [size]="found.size" (choose)="number.set($event)" />
        } @else {
          <p class="card-body pt-0 mb-0 text-secondary">{{ 'Jamais parti.' | translate }}</p>
        }
      </section>
    }
  `,
})
export class ScenarioRuns {
  readonly scenario = input.required<string>();
  /** Son nom enregistré, pour la question à Kiwa. */
  readonly name = input.required<string>();
  readonly names = input.required<Names>();
  /** Son lieu, pour revoir un départ. */
  readonly place = input<string | null>(null);
  /** Un appareil est-il en ligne en ce moment ? */
  readonly online = input.required<(device: string) => boolean | undefined>();

  protected readonly assistant = inject(Assistant);
  protected readonly number = signal(1);
  protected readonly opened = signal<string | null>(null);
  private readonly resource = httpResource<Page<ScenarioRun>>(() => ({ url: `/api/scenarios/${this.scenario()}/runs`, params: { page: this.number() } }));
  protected readonly page = latest(this.resource, this.scenario);
  protected readonly rows = computed(() => (this.page()?.items ?? []).map((run) => {
    const story = runStory(run, this.names());
    return {
      key: `${run.at} ${run.back}`, at: run.at, story, icon: run.result === 'held' ? 'bi-slash-circle' : run.result === 'stopped' ? 'bi-stop-circle' : run.result === 'sent' ? 'bi-send' : markIcons[story.mark],
      offline: story.missed && this.online()(story.missed) === false ? story.missed : null,
      question: this.assistant.available() ? this.questionOn(run, story) : null,
    };
  }));

  constructor() {
    refreshOnChange(reloader(this.resource), 1000);
  }

  private questionOn(run: ScenarioRun, { when: date }: RunStory): string | null {
    const about = { name: this.name(), date };
    if (run.result === 'held') return t("Pourquoi le scénario « {{name}} » n'est-il pas parti le {{date}} ?", about);
    return run.result === 'failed' ? t("Pourquoi le scénario « {{name}} » n'a-t-il pas abouti le {{date}} ?", about) : null;
  }
}
