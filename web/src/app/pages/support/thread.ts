import { HttpClient, httpResource } from '@angular/common/http';
import { Component, computed, effect, inject, input, signal, untracked } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { TranslatePipe } from '@ngx-translate/core';
import { firstValueFrom } from 'rxjs';
import { errorMessage } from '../../core/errors';
import { dateTime } from '../../core/format';
import { HelpMessage, HelpThread, helpMaxText, helpStates, helpSubjects } from '../../core/help';
import { latest } from '../../core/latest';
import { Live } from '../../core/live';
import { reloader } from '../../core/refresh';
import { Toasts } from '../../core/toasts';
import { mark, t } from '../../core/translation';
import { Band } from '../../shared/band';
import { Dialogs } from '../../shared/dialogs';
import { privateImage } from '../../shared/private-image';
import { ScreenshotPicker } from '../../shared/screenshot-picker';

/** La capture jointe à un message, lue avec le jeton de la session. */
@Component({
  selector: 'kiwibi-help-image',
  imports: [TranslatePipe],
  template: `
    @if (image.source(); as source) {
      <a [href]="source" target="_blank" rel="noopener">
        <img class="kb-help-image" [src]="source" [alt]="'Capture d\\'écran jointe' | translate" />
      </a>
    } @else if (image.failed()) {
      <span class="small text-secondary">{{ 'La capture n\\'a pas pu être lue.' | translate }}</span>
    }
  `,
})
export class HelpImage {
  readonly message = input.required<string>();
  protected readonly image = privateImage(() => `/api/help/images/${this.message()}`);
}

/** Une demande d'aide : les messages échangés avec l'équipe, la réponse, la fermeture. */
@Component({
  imports: [Band, FormsModule, HelpImage, ScreenshotPicker, TranslatePipe],
  template: `
    <kiwibi-band [heading]="heading()" [parent]="{ name: parentName | translate, link: '/support' }" />
    <div class="kb-content">
      @if (problem(); as message) {
        <div class="kb-alert" role="alert">
          <i class="bi bi-exclamation-triangle" aria-hidden="true"></i>
          <span class="flex-grow-1">{{ message }}</span>
          <button type="button" class="btn btn-plain" (click)="thread.reload()">{{ 'Réessayer' | translate }}</button>
        </div>
      }
      @if (found(); as f) {
        <section class="card" [attr.aria-label]="'Messages' | translate">
          <div class="card-header kb-head">
            <div class="d-flex flex-wrap align-items-center gap-2">
              <span class="badge" [class]="state().tone">{{ state().name }}</span>
              @if (f.deviceName) { <span class="text-secondary">{{ f.deviceName }}</span> }
            </div>
            @if (f.state !== 'closed') {
              <button type="button" class="btn btn-plain" [disabled]="busy()" (click)="close()">
                <i class="bi bi-check2-circle me-1" aria-hidden="true"></i>{{ 'Fermer la demande' | translate }}
              </button>
            }
          </div>
          <ol class="list-unstyled card-body kb-help-thread mb-0">
            @for (message of messages(); track message.id) {
              <li class="kb-help-message" [class.kb-help-support]="message.fromSupport">
                <div class="small text-secondary">
                  <strong>{{ message.who }}</strong> · {{ message.when }}
                </div>
                <p class="mb-1 text-break kb-help-text">{{ message.text }}</p>
                @if (message.image) {
                  <kiwibi-help-image [message]="message.id" />
                }
              </li>
            }
          </ol>
          <form class="card-footer" novalidate (submit)="$event.preventDefault(); write()">
            <label class="form-label" for="help-reply">
              @if (f.state === 'closed') {
                {{ 'Écrire de nouveau (la demande sera rouverte)' | translate }}
              } @else {
                {{ 'Votre réponse' | translate }}
              }
            </label>
            <textarea id="help-reply" class="form-control" name="text" rows="4" [maxlength]="maxText" [(ngModel)]="text"></textarea>
            <kiwibi-screenshot-picker class="d-block mt-2" [label]="'Capture d\\'écran (facultative)' | translate" [(image)]="image" />
            <button type="submit" class="btn btn-primary mt-2" [disabled]="busy()">
              <i class="bi bi-send me-1" aria-hidden="true"></i>{{ 'Envoyer' | translate }}
            </button>
          </form>
        </section>
      } @else if (!problem()) {
        <p class="text-secondary">{{ 'Chargement…' | translate }}</p>
      }
    </div>
  `,
})
export class SupportThread {
  private readonly http = inject(HttpClient);
  private readonly dialogs = inject(Dialogs);
  private readonly toasts = inject(Toasts);

  /** L'identifiant de la demande, lu dans l'adresse. */
  readonly ref = input.required<string>({ alias: 'id' });
  readonly thread = httpResource<HelpThread>(() => `/api/help/${encodeURIComponent(this.ref())}`);

  protected readonly parentName = mark('Aide et support');
  protected readonly maxText = helpMaxText;
  protected readonly found = latest(this.thread);
  private readonly reload = reloader(this.thread);
  protected readonly busy = signal(false);
  protected text = '';
  protected readonly image = signal<string | null>(null);

  constructor() {
    const live = inject(Live);
    effect(() => {
      const mine = live.mine();
      if (mine?.kind === 'help' && mine.id === untracked(this.ref)) untracked(this.reload);
    });
  }

  protected readonly heading = computed(() => {
    const f = this.found();
    return f ? t(helpSubjects[f.subject]) : t('Demande d\'aide');
  });
  protected readonly state = computed(() => {
    const s = helpStates[this.found()?.state ?? 'waiting'];
    return { name: t(s.name), tone: s.tone };
  });
  protected readonly messages = computed(() =>
    (this.found()?.messages ?? []).map((m: HelpMessage) => ({
      ...m,
      who: m.fromSupport ? t('{{name}}, de l\'équipe Kiwibi', { name: m.authorName }) : m.authorName,
      when: dateTime(m.at),
    })),
  );
  protected readonly problem = computed(() => {
    const error = this.thread.error();
    return error ? errorMessage(error) : null;
  });

  protected async write(): Promise<void> {
    if (this.busy()) return;
    if (!this.text.trim()) {
      this.toasts.failure(t('Écrivez votre message.'));
      return;
    }
    this.busy.set(true);
    try {
      await firstValueFrom(this.http.post(`/api/help/${encodeURIComponent(this.ref())}/messages`, { text: this.text, image: this.image() }));
      this.text = '';
      this.image.set(null);
      this.toasts.success(t('Message envoyé.'));
    } catch (error) {
      this.toasts.failure(errorMessage(error));
    } finally {
      this.busy.set(false);
    }
    this.reload();
  }

  protected async close(): Promise<void> {
    const done = await this.dialogs.confirm(
      t('Fermer la demande'), t('Fermez-la si votre problème est réglé. Vous pourrez la rouvrir en écrivant de nouveau.'), t('Fermer la demande'),
      () => firstValueFrom(this.http.post(`/api/help/${encodeURIComponent(this.ref())}/close`, {})),
    );
    if (done) this.reload();
  }
}
