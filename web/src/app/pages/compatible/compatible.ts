import { httpResource } from '@angular/common/http';
import { Component, computed, inject, input } from '@angular/core';
import { RouterLink } from '@angular/router';
import { TranslatePipe } from '@ngx-translate/core';
import { guidePage } from '../../core/assistant';
import { Compatible, Spoken, guideOf, needs } from '../../core/compatible';
import { errorMessage } from '../../core/errors';
import { latest } from '../../core/latest';
import { language } from '../../core/locale';
import { t } from '../../core/translation';
import { Band } from '../../shared/band';
import { CompatibleActions } from './compatible-actions';
import { CompatibleAnswer } from './compatible-answer';

/** La fiche d'un appareil du commerce : marche-t-il avec Kiwibi, qu'en aura-t-on, et comment l'installer. */
@Component({
  imports: [Band, CompatibleAnswer, RouterLink, TranslatePipe],
  template: `
    <kiwibi-band [heading]="device()?.name ?? ('Un appareil' | translate)" [parent]="parent()" />
    <div class="kb-content kb-guide">
      @if (device(); as it) {
        <section class="card mb-0 kb-compatible" [class]="it.answer">
          <div class="card-body d-grid gap-3">
            <div class="d-flex align-items-center gap-3">
              <span class="kb-kind large" [class]="it.color"><i class="bi" [class]="it.icon" aria-hidden="true"></i></span>
              <div class="kb-shrink">
                <h2 class="h4 mb-0"><kiwibi-answer [answer]="it.answer" /></h2>
                <span class="text-secondary">{{ it.kind }}@if (it.about) { · {{ it.about }} }</span>
              </div>
            </div>
            <p class="mb-0">{{ it.why }}</p>
            @if (it.answer === 'should' || it.answer === 'computer') {
              <p class="text-secondary mb-0">{{ "Kiwibi connaît sa façon de parler, mais personne ne nous a encore dit l'avoir essayé." | translate }}</p>
            } @else if (it.answer === 'tried') {
              <p class="text-secondary mb-0">{{ "Quelqu'un l'a fait marcher avec Kiwibi." | translate }}</p>
            }
          </div>
        </section>
        @if (it.does.length) {
          <section class="card mb-0" aria-labelledby="does">
            <div class="card-body">
              <h3 id="does" class="h5">{{ 'Dans Kiwibi, vous aurez' | translate }}</h3>
              <ul class="kb-does">
                @for (one of it.does; track one) { <li><i class="bi bi-check2" aria-hidden="true"></i>{{ one }}</li> }
              </ul>
            </div>
          </section>
        }
        @if (it.entry !== 'none') {
          <section class="card mb-0" aria-labelledby="install">
            <div class="card-body d-grid gap-3">
              <h3 id="install" class="h5 mb-0">{{ "Pour l'installer" | translate }}</h3>
              @if (ready()) {
                <p class="mb-0">{{ 'Vous avez déjà tout ce qu\\'il faut.' | translate }}</p>
              } @else if (required(); as list) {
                <div>
                  <p class="mb-1">{{ "Il vous faut, en plus de l'appareil :" | translate }}</p>
                  <ul class="mb-0">@for (one of list; track one) { <li>{{ one | translate }}</li> }</ul>
                </div>
              }
              <div class="d-flex flex-wrap gap-2">
                @if (ready()) {
                  <button type="button" class="btn btn-primary" (click)="add(it)">{{ "L'ajouter" | translate }}</button>
                }
                @if (outside(); as page) {
                  <a class="btn btn-primary" [href]="page" target="_blank" rel="noopener">{{ 'Ouvrir le guide' | translate }}<i class="bi bi-box-arrow-up-right ms-2" aria-hidden="true"></i><span class="visually-hidden">{{ '(nouvel onglet)' | translate }}</span></a>
                } @else {
                  <a class="btn" [class]="ready() ? 'btn-plain' : 'btn-primary'" [routerLink]="['/help', it.entry]">{{ 'Ouvrir le guide' | translate }}</a>
                }
              </div>
            </div>
          </section>
        } @else if (it.instead.length) {
          <section class="card mb-0" aria-labelledby="instead">
            <div class="card-body d-grid gap-3">
              <h3 id="instead" class="h5 mb-0">{{ 'À la place' | translate }}</h3>
              @if (appliance()) {
                <p class="mb-0">{{ 'Une prise qui mesure la consommation peut dire quand la machine a fini, si sa puissance convient à la prise.' | translate }}</p>
              }
              <div class="kb-hits">
                @for (one of it.instead; track one.id) {
                  <a [routerLink]="['/help/device']" [queryParams]="{ id: one.id }">
                    <span class="kb-kind" [class]="one.color"><i class="bi" [class]="one.icon" aria-hidden="true"></i></span>
                    <span class="kb-hit-name"><strong>{{ one.name }}</strong><small>{{ one.kind }}</small></span>
                    <kiwibi-answer [answer]="one.answer" />
                    <i class="bi bi-chevron-right" aria-hidden="true"></i>
                  </a>
                }
              </div>
            </div>
          </section>
        }
      } @else if (failure(); as text) {
        <div class="kb-alert" role="alert"><i class="bi bi-exclamation-triangle" aria-hidden="true"></i>{{ text }}</div>
      }
    </div>
  `,
})
export class CompatiblePage {
  readonly id = input<string>();

  private readonly actions = inject(CompatibleActions);
  private readonly resource = httpResource<Compatible>(() => {
    language();   // la fiche est écrite dans la langue de la personne
    return { url: '/api/compatible/one', params: { id: this.id() ?? '' } };
  });
  protected readonly device = latest(this.resource, this.id);
  protected readonly failure = computed(() => (this.resource.error() ? errorMessage(this.resource.error()) : null));
  protected readonly parent = computed(() => ({ name: t('Aide'), link: '/help', params: { q: this.device()?.name } }));
  protected readonly ready = computed(() => !!this.device() && this.actions.ready(this.device()!));
  protected readonly required = computed(() => needs[this.device()?.entry ?? 'none']);
  protected readonly appliance = computed(() => this.device()?.instead.some((one) => one.entry === 'plug') && this.device()?.id.endsWith('|*'));
  protected readonly outside = computed(() => {
    const page = guideOf(this.device()?.entry ?? 'none')?.page;
    return page ? guidePage(page[language() === 'en' ? 1 : 0]) : null;
  });

  protected async add(device: Compatible): Promise<void> {
    await this.actions.start(device.entry as Spoken, device);
  }
}
