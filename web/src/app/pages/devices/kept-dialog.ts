import { httpResource } from '@angular/common/http';
import { Component, OnInit, computed, signal } from '@angular/core';
import { TranslatePipe } from '@ngx-translate/core';
import { Gap, Gaps, everyText, gapCause, gapSpan, keptText } from '../../core/gaps';
import { delayText } from '../../core/alerts';
import { latest } from '../../core/latest';
import { locale } from '../../core/locale';
import { mark, t } from '../../core/translation';
import { DialogBase } from '../../shared/dialog-base';
import { DialogFrame } from '../../shared/dialog-frame';

const icons: Record<Gap['cause'], string> = {
  unknown: 'bi-question-circle', offline: 'bi-wifi-off', place: 'bi-house-exclamation', power: 'bi-plug', network: 'bi-wifi-off', kiwibi: 'bi-cloud-slash', tooMany: 'bi-chat-dots', boxFull: 'bi-hdd',
};

/** « Mesures gardées » : combien, ce qui manque, et pourquoi si Kiwibi le sait. */
@Component({
  imports: [DialogFrame, TranslatePipe],
  template: `
    <kiwibi-dialog [heading]="'Mesures gardées' | translate" [label]="'Fermer' | translate" [closeOnly]="true" (save)="close()" (cancel)="close()">
      <div class="d-grid gap-3">
        <div class="btn-group" role="group" [attr.aria-label]="'Durée' | translate">
          @for (range of ranges; track range.hours) {
            <button type="button" class="btn btn-plain" [class.active]="hours() === range.hours" [attr.aria-pressed]="hours() === range.hours" (click)="hours.set(range.hours)">{{ range.name | translate }}</button>
          }
        </div>
        @if (found(); as f) {
          <dl class="kb-kept">
            @for (fact of facts(); track fact.name) {
              <div><dt>{{ fact.name }}</dt><dd>{{ fact.value }}</dd></div>
            }
          </dl>
          <section>
            <h3 class="h6">{{ 'Ce qui manque' | translate }}</h3>
            @if (f.count) {
              <ul class="kb-gaps">
                @for (gap of gaps(); track gap.since) {
                  <li><i class="bi" [class]="gap.icon" aria-hidden="true"></i><div><strong>{{ gap.span }}</strong><div class="small text-secondary">{{ gap.cause }}</div></div></li>
                }
              </ul>
              @if (f.count > f.gaps.length) {
                <p class="small text-secondary mt-2 mb-0">{{ 'Seuls les {{count}} plus récents sont montrés.' | translate: { count: f.gaps.length } }}</p>
              }
            } @else {
              <p class="mb-0">{{ (f.judged ? text.nothing : text.unknown) | translate }}</p>
            }
          </section>
          <section>
            <h3 class="h6">{{ 'Bon à savoir' | translate }}</h3>
            <ul class="small text-secondary mb-0 ps-3">
              @if (f.everySeconds; as seconds) { <li>{{ every(seconds) }}</li> }
              <li>{{ 'Les pics sont gardés : pour chaque minute, la valeur la plus basse et la plus haute.' | translate }}</li>
              @if (f.keptSeconds; as seconds) {
                <li>{{ kept(seconds) }} {{ 'Il les envoie au retour, avec leurs vraies heures.' | translate }}</li>
                <li>{{ 'Si le courant est coupé aussi, la dernière minute peut manquer.' | translate }}</li>
              }
              @if (!keeps) { <li>{{ "Cet appareil ne garde rien pendant une coupure : ce qu'il mesure alors est perdu." | translate }}</li> }
            </ul>
          </section>
        } @else if (resource.error()) {
          <p class="kb-alert mb-0" role="alert"><i class="bi bi-exclamation-triangle" aria-hidden="true"></i>{{ "L'historique n'a pas pu être lu." | translate }}</p>
        } @else {
          <p class="text-secondary mb-0">{{ 'Chargement…' | translate }}</p>
        }
      </div>
    </kiwibi-dialog>
  `,
})
export class KeptDialog extends DialogBase implements OnInit {
  device = '';
  metric = '';
  /** Une carte peut garder ses mesures pendant une coupure ; un capteur du commerce, non. */
  keeps = true;

  protected readonly ranges = [{ hours: 24, name: mark('24 h') }, { hours: 168, name: mark('7 jours') }, { hours: 720, name: mark('30 jours') }];
  protected readonly text = { nothing: mark('Aucune mesure ne manque.'), unknown: mark("Trop peu de mesures pour le moment : Kiwibi ne connaît pas encore le rythme de cet appareil.") };
  protected readonly every = everyText;
  protected readonly kept = keptText;
  /** La durée montrée à l'ouverture. */
  start = 24;
  protected readonly hours = signal(24);
  protected readonly resource = httpResource<Gaps>(() => ({ url: `/api/devices/${encodeURIComponent(this.device)}/gaps`, params: { metric: this.metric, hours: this.hours() } }));
  protected readonly found = latest(this.resource, this.hours);
  protected readonly gaps = computed(() =>
    [...(this.found()?.gaps ?? [])].reverse().map((gap) => ({ since: gap.since, span: gapSpan(gap), cause: gapCause(gap, this.keeps), icon: icons[gap.cause] })));
  ngOnInit(): void {
    this.hours.set(this.start);
  }

  protected readonly facts = computed(() => {
    const f = this.found()!;
    const count = (value: number) => value.toLocaleString(locale());
    return [
      ...(f.judged ? [{ name: t('sans mesure'), value: f.missing ? delayText(f.missing) : '0' }] : []),
      { name: t('mesures gardées'), value: count(f.readings) },
      ...(f.late ? [{ name: t('envois en retard'), value: count(f.late) }] : []),
      ...(f.skipped ? [{ name: t('messages écartés'), value: count(f.skipped) }] : []),
      ...(f.lost ? [{ name: t('envois perdus'), value: count(f.lost) }] : []),
    ];
  });
}
