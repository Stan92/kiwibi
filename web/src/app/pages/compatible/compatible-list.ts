import { httpResource } from '@angular/common/http';
import { Component, computed, input, linkedSignal, output } from '@angular/core';
import { TranslatePipe } from '@ngx-translate/core';
import { Compatible, Spoken } from '../../core/compatible';
import { latest } from '../../core/latest';
import { language } from '../../core/locale';
import { mark, t } from '../../core/translation';
import { CompatibleAnswer } from './compatible-answer';

/** Les appareils du commerce qui répondent à une recherche ; aucun : de quoi découvrir l'appareil avec Kiwibi. */
@Component({
  selector: 'kiwibi-compatible-list',
  imports: [CompatibleAnswer, TranslatePipe],
  template: `
    <div aria-live="polite">
      @if (text().length > 1) {
        @if (error()) {
          <p class="text-secondary mb-0">{{ "La liste des appareils n'a pas pu être lue. Réessayez dans un instant." | translate }}</p>
        } @else if (result(); as now) {
          @if (now.found.length) {
            <div class="kb-hits">
              @for (one of now.found; track one.id) {
                <button type="button" (click)="picked.emit(one)">
                  <span class="kb-kind" [class]="one.color"><i class="bi" [class]="one.icon" aria-hidden="true"></i></span>
                  <span class="kb-hit-name"><strong>{{ one.name }}</strong><small>{{ one.kind }}@if (one.about) { · {{ one.about }} }</small></span>
                  <kiwibi-answer [answer]="one.answer" />
                  <i class="bi bi-chevron-right" aria-hidden="true"></i>
                </button>
              }
            </div>
            @if (more(); as rest) { <p class="small text-secondary mt-2 mb-0">{{ rest }}</p> }
          } @else {
            <section class="card mb-0" aria-labelledby="unknown-device">
              <div class="card-body d-grid gap-3">
                <div>
                  <h3 id="unknown-device" class="h5 mb-1">{{ 'Nous ne connaissons pas cet appareil' | translate }}</h3>
                  <p class="text-secondary mb-0">{{ 'Il peut quand même marcher. Que lisez-vous sur sa boîte, ou dans ses réglages ?' | translate }}</p>
                </div>
                <div class="kb-choices">
                  @for (one of spoken; track one.code) {
                    <button type="button" (click)="heard.emit(one.code)">
                      <span class="kb-kind" [class]="one.color"><i class="bi" [class]="one.icon" aria-hidden="true"></i></span>
                      <span><strong>{{ one.name | translate }}</strong><span class="detail">{{ one.detail | translate }}</span></span>
                    </button>
                  }
                  <button type="button" [attr.aria-expanded]="lost()" (click)="lost.set(!lost())">
                    <span class="kb-kind other"><i class="bi bi-question-lg" aria-hidden="true"></i></span>
                    <span><strong>{{ 'Rien de tout ça, ou je ne sais pas' | translate }}</strong><span class="detail">{{ 'Où regarder' | translate }}</span></span>
                  </button>
                </div>
                @if (lost()) {
                  <ul class="mb-0">
                    <li>{{ 'Sur la boîte, cherchez un petit logo : Zigbee est un Z dans un rond.' | translate }}</li>
                    <li>{{ "Dans l'application de l'appareil, cherchez « MQTT » dans les réglages avancés." | translate }}</li>
                    <li>{{ "S'il ne parle qu'à l'application de sa marque, Kiwibi ne peut rien recevoir de lui. Cherchez plutôt un appareil du même genre qui marche, par exemple « prise Zigbee »." | translate }}</li>
                  </ul>
                }
              </div>
            </section>
          }
        } @else {
          <p class="text-secondary mb-0">{{ 'Recherche…' | translate }}</p>
        }
      }
    </div>
  `,
})
export class CompatibleList {
  readonly text = input.required<string>();
  /** Un appareil touché. */
  readonly picked = output<Compatible>();
  /** Ce que la personne lit sur la boîte d'un appareil inconnu. */
  readonly heard = output<Spoken>();

  private readonly resource = httpResource<{ known: number; total: number; found: Compatible[] }>(() => {
    language();   // les réponses sont écrites dans la langue de la personne
    return this.text().length > 1 ? { url: '/api/compatible', params: { q: this.text() } } : undefined;
  });
  protected readonly result = latest(this.resource);
  protected readonly error = this.resource.error;
  protected readonly lost = linkedSignal<string, boolean>({ source: this.text, computation: () => false });
  protected readonly more = computed(() => {
    const { total, found } = this.result()!;
    return total > found.length ? t('{{count}} appareils répondent : ajoutez la référence écrite sur la boîte.', { count: total }) : null;
  });

  protected readonly spoken: { code: Spoken; icon: string; color: string; name: string; detail: string }[] = [
    { code: 'sensor', icon: 'bi-broadcast', color: 'temperature', name: mark('MQTT, Shelly ou Tasmota'), detail: mark("Kiwibi attend ses messages, puis vous aide à les comprendre") },
    { code: 'zigbee', icon: 'bi-diagram-3', color: 'gateway', name: mark('Zigbee'), detail: mark("Il se décrit tout seul, avec une petite antenne") },
    { code: 'machine', icon: 'bi-gear-wide-connected', color: 'heat', name: mark('Modbus ou RS485'), detail: mark('Kiwibi explore la machine et montre ce qui bouge') },
  ];
}
