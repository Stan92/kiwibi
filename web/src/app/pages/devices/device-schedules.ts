import { httpResource } from '@angular/common/http';
import { Component, computed, effect, inject, input, output } from '@angular/core';
import { Clock } from '../../core/clock';
import { Catalog, summary } from '../../core/catalog';
import { dateTime } from '../../core/format';
import { latest } from '../../core/latest';
import { localPages } from '../../core/local-pages';
import { Device } from '../../core/models';
import { refreshOnChange, reloader } from '../../core/refresh';
import { Schedule, comingText, resultText, timetableText } from '../../core/schedules';
import { Names, elementName, stepText } from '../../core/scenarios';
import { targetsOf } from '../../core/targets';
import { Session } from '../../core/session';
import { Dialogs } from '../../shared/dialogs';
import { MenuAction, MoreMenu } from '../../shared/more-menu';
import { Pager } from '../../shared/pager';
import { ScheduleActions } from '../../shared/schedule-actions';
import { ScheduleDialog } from './schedule-dialog';
import { RouterLink } from '@angular/router';
import { TranslatePipe } from '@ngx-translate/core';
import { t } from '../../core/translation';

/** Ce que Kiwibi enverra de lui-même à un appareil. Rien ne s'affiche s'il n'y a rien à lire ni à programmer. */
@Component({
  selector: 'kiwibi-device-schedules',
  imports: [MoreMenu, Pager, RouterLink, TranslatePipe],
  template: `
    @if (coming(); as next) {
      <section class="card mb-3" aria-labelledby="coming-title">
        <div class="card-header kb-head flex-wrap">
          <h2 class="h3 mb-0" id="coming-title">{{ 'À venir' | translate }}</h2>
          <a class="btn btn-plain" routerLink="/automations" [queryParams]="{ tab: 'calendar', device: device().id }">
            <i class="bi bi-calendar3 me-1" aria-hidden="true"></i>{{ 'Voir dans le calendrier' | translate }}
          </a>
        </div>
        <ul class="kb-rows">
          @for (row of next; track row.id) {
            <li><i class="bi kb-step if" [class]="row.icon" aria-hidden="true"></i><div class="what"><strong>{{ row.when }}</strong><div class="small text-break">{{ row.text }}</div></div></li>
          }
        </ul>
      </section>
    }
    @if (rows().length || (session.canManage() && targets().length) || resource.error()) {
      <section class="card" [attr.aria-label]="'Commandes programmées' | translate">
        <div class="card-header kb-head flex-wrap">
          <h2 class="h3 mb-0">{{ 'Commandes programmées' | translate }}</h2>
          <div class="d-flex flex-wrap gap-2">
            @if (session.canManage() && targets().length) {
              <button type="button" class="btn btn-primary" (click)="edit(null)">
                <i class="bi bi-clock me-1" aria-hidden="true"></i>{{ 'Programmer' | translate }}
              </button>
            }
          </div>
        </div>
        @if (resource.error()) {
          <p class="card-body pt-0 mb-0" role="alert">
            {{ "Les commandes programmées n'ont pas pu être lues." | translate }}
            <button type="button" class="btn btn-link p-0 align-baseline" (click)="resource.reload()">{{ 'Réessayer' | translate }}</button>
          </p>
        } @else if (rows().length) {
          <div class="table-responsive">
            <table class="table table-striped kb-table">
              <thead>
                <tr>
                  <th scope="col">{{ 'Commande' | translate }}</th><th scope="col">{{ 'Quand' | translate }}</th><th scope="col">{{ 'Prochaine fois' | translate }}</th><th scope="col">{{ 'Dernière fois' | translate }}</th>
                  @if (session.canManage()) {
                    <th scope="col" class="kb-fit"><span class="visually-hidden">{{ 'Actions' | translate }}</span></th>
                  }
                </tr>
              </thead>
              <tbody>
                @for (row of pages.rows(); track row.one.id) {
                  <tr class="kb-openable">
                    <td>
                      @if (session.canManage()) { <button type="button" class="kb-open" (click)="edit(row.one)">{{ row.name }}</button> } @else { <strong>{{ row.name }}</strong> }
                      @if (row.detail) {
                        <div class="small text-secondary text-break">{{ row.detail }}</div>
                      }
                      <div class="small text-secondary">@if (row.one.author; as author) { {{ 'par {{name}}' | translate: { name: author.displayName } }} } @else { {{ 'par une personne retirée' | translate }} }</div>
                    </td>
                    <td>{{ row.when }}</td>
                    <td [attr.data-label]="'Prochaine fois' | translate">
                      @if (!row.one.enabled) {
                        <span class="text-secondary"><i class="bi bi-pause-fill" aria-hidden="true"></i> {{ 'Suspendue' | translate }}</span>
                      } @else {
                        @if (row.one.nextAt) { {{ dateTime(row.one.nextAt) }} } @else { {{ 'Aucune' | translate }} }
                      }
                    </td>
                    <td [attr.data-label]="'Dernière fois' | translate">
                      @if (row.result) {
                        {{ row.result }}
                        @if (row.one.lastAt && !row.one.waiting) {
                          <div class="small text-secondary">{{ dateTime(row.one.lastAt) }}</div>
                        }
                      } @else {
                        <span class="text-secondary">{{ 'Jamais' | translate }}</span>
                      }
                    </td>
                    @if (session.canManage()) {
                      <td class="kb-fit">
                        <kiwibi-more [label]="more(row.name)" [actions]="actionsFor(row)" />
                      </td>
                    }
                  </tr>
                }
              </tbody>
            </table>
          </div>
          <kiwibi-pager [label]="'commandes programmées' | translate" [current]="pages.page()" [total]="pages.total()" [size]="pages.size" (choose)="pages.choose($event)" />
        } @else if (list()) {
          <p class="card-body pt-0 text-secondary mb-0">{{ "Rien de programmé : une commande peut partir d'elle-même, une fois ou chaque semaine." | translate }}</p>
        }
      </section>
    }
  `,
})
export class DeviceSchedules {
  readonly device = input.required<Device>();
  /** Le lieu est en pause : ce qui est prévu pourrait ne pas partir, rien n'est promis. */
  readonly paused = input(false);

  private readonly dialogs = inject(Dialogs);
  private readonly actions = inject(ScheduleActions);
  private readonly catalog = inject(Catalog);
  private readonly clock = inject(Clock);
  protected readonly session = inject(Session);
  protected readonly dateTime = dateTime;
  protected readonly more = (name: string) => t('Autres actions pour {{name}}', { name });

  private readonly deviceId = computed(() => this.device().id);
  protected readonly resource = httpResource<Schedule[]>(() => `/api/devices/${encodeURIComponent(this.deviceId())}/schedules`);
  protected readonly list = latest(this.resource, this.deviceId);
  private readonly words = computed(() => this.catalog.of(this.deviceId()));
  protected readonly targets = computed(() => targetsOf(this.device(), this.words()));
  private readonly names: Names = { words: () => this.words(), device: () => this.device() };
  // Une fin de durée se voit sous son réglage.
  protected readonly rows = computed(() => (this.list() ?? []).filter((one) => !one.undoes).map((one) => {
    const [order, element] = [this.words().order(one.type), elementName(one, this.names)];
    // « Salon », puis « Allumer » ou « Luminosité : 40 % » dessous.
    if (element) return { one, name: element, detail: stepText(one, this.names) ?? '', when: timetableText(one), result: resultText(one) };
    return { one, name: order?.name ?? one.type, detail: order ? summary(order, one.data) : '', when: timetableText(one), result: resultText(one) };
  }));
  protected readonly pages = localPages(this.rows);
  readonly total = output<number>();
  /** Les trois prochaines fois, sans celles que l'on a demandé de sauter. */
  protected readonly coming = computed(() => {
    const now = this.clock.now();
    const next = this.rows().filter(({ one }) => one.enabled && !one.waiting && one.nextAt && one.nextAt !== one.skipAt && Date.parse(one.nextAt) > now)
      .sort((a, b) => Date.parse(a.one.nextAt!) - Date.parse(b.one.nextAt!)).slice(0, 3)
      .map(({ one, name, detail }) => ({
        id: one.id, when: comingText(new Date(one.nextAt!), new Date(now)), text: [name, detail].filter(Boolean).join(' : '),
        icon: one.sun === 'rise' ? 'bi-sunrise' : one.sun ? 'bi-sunset' : 'bi-clock',
      }));
    return next.length && !this.paused() ? next : null;
  });

  private readonly reload = reloader(this.resource);

  constructor() {
    refreshOnChange(this.reload, 1000);
    effect(() => this.total.emit(this.rows().length));
  }

  protected actionsFor(row: { one: Schedule; name: string; when: string }): MenuAction[] {
    return this.actions.of(row.one, row.name, row.when, () => this.edit(row.one), () => this.reload());
  }

  /** Une nouvelle programmation, ou une à changer ; « targets » : ce que l'on peut y choisir. */
  async edit(schedule: Schedule | null, targets = this.targets()): Promise<boolean> {
    const { done } = await this.dialogs.open(ScheduleDialog, { device: this.device(), targets, schedule });
    if (done) this.reload();
    return done;
  }
}
