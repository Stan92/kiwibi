import { HttpClient, httpResource } from '@angular/common/http';
import { Component, computed, inject, input, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { errorMessage } from '@kiwibi/core/errors';
import { dateTime } from '@kiwibi/core/format';
import { deviceSummary, helpMaxText, helpStates, helpSubjects } from '@kiwibi/core/help';
import { latest } from '@kiwibi/core/latest';
import { Toasts } from '@kiwibi/core/toasts';
import { mark, t } from '@kiwibi/core/translation';
import { Band } from '@kiwibi/shared/band';
import { Dialogs } from '@kiwibi/shared/dialogs';
import { privateImage } from '@kiwibi/shared/private-image';
import { TranslatePipe } from '@ngx-translate/core';
import { firstValueFrom } from 'rxjs';
import { roleNames as clientRoles } from '@kiwibi/core/models';
import { liveRequest } from '../../core/live';
import { HelpDetail } from '../../core/models';

/** La capture jointe par le client : l'administration la lit par sa propre route, avec son cookie. */
@Component({
  selector: 'kiwibi-help-capture',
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
export class HelpCapture {
  readonly message = input.required<string>();
  protected readonly image = privateImage(() => `/api/help/images/${this.message()}`);
}

/** Une demande d'aide d'un client : le contexte, les messages, la réponse. Répondre et fermer passent par Kiwibi. */
@Component({
  imports: [Band, FormsModule, HelpCapture, RouterLink, TranslatePipe],
  template: `
    <kiwibi-band [heading]="heading()" [parent]="{ name: parentName | translate, link: '/help' }" [home]="'Administration' | translate" />
    <div class="kb-content">
      @if (problem(); as message) {
        <div class="kb-alert" role="alert"><i class="bi bi-exclamation-triangle" aria-hidden="true"></i>{{ message }}</div>
      }
      @if (found(); as f) {
        <div class="row g-3">
          <div class="col-lg-8">
            <section class="card" [attr.aria-label]="'Messages' | translate">
              <div class="card-header kb-head">
                <div>
                  <span class="badge" [class]="state().tone">{{ state().name }}</span>
                  <span class="ms-2">{{ f.authorName }} · <a [routerLink]="['/accounts', f.accountId]">{{ f.account }}</a></span>
                </div>
                <div class="d-flex flex-wrap gap-2">
                  @if (f.mine) {
                    <button type="button" class="btn btn-plain" [disabled]="busy()" (click)="assign(false)">{{ 'Laisser' | translate }}</button>
                  } @else {
                    <button type="button" class="btn btn-plain" [disabled]="busy()" (click)="assign(true)">{{ 'Prendre' | translate }}</button>
                  }
                  @if (f.state !== 'closed') {
                    <button type="button" class="btn btn-plain" [disabled]="busy()" (click)="close()">{{ 'Fermer la demande' | translate }}</button>
                  }
                </div>
              </div>
              <ol class="list-unstyled card-body kb-help-thread mb-0">
                @for (m of messages(); track m.id) {
                  <li class="kb-help-message" [class.kb-help-support]="m.fromSupport">
                    <div class="small text-secondary"><strong>{{ m.who }}</strong> · {{ m.when }}</div>
                    <p class="mb-1 text-break kb-help-text">{{ m.text }}</p>
                    @if (m.image) { <kiwibi-help-capture [message]="m.id" /> }
                  </li>
                }
                @for (p of f.pending; track p.id) {
                  <li class="kb-help-message kb-help-support text-secondary">
                    <span class="spinner-border spinner-border-sm me-2" aria-hidden="true"></span>{{ '@request-pending' | translate }}
                  </li>
                }
              </ol>
              <form class="card-footer" novalidate (submit)="$event.preventDefault(); reply()">
                <label class="form-label" for="help-answer">{{ 'Votre réponse' | translate }}</label>
                <textarea id="help-answer" class="form-control" name="text" rows="5" [maxlength]="maxText" [(ngModel)]="text"></textarea>
                <div class="form-text">{{ 'Le client la reçoit dans Kiwibi, par e-mail et sur son téléphone, signée de votre prénom.' | translate }}</div>
                <button type="submit" class="btn btn-primary mt-2" [disabled]="busy()">
                  <i class="bi bi-send me-1" aria-hidden="true"></i>{{ 'Répondre' | translate }}
                </button>
              </form>
            </section>
          </div>
          <div class="col-lg-4">
            <section class="card" [attr.aria-label]="'Contexte' | translate">
              <div class="card-header kb-head"><h2 class="h3 mb-0">{{ 'Contexte' | translate }}</h2></div>
              <dl class="card-body kb-facts kb-help-context small mb-0">
                <dt>{{ 'Écrite' | translate }}</dt><dd>{{ created() }}</dd>
                <dt>{{ 'Rôle' | translate }}</dt><dd>{{ role() }}</dd>
                <dt>{{ 'Version de Kiwibi' | translate }}</dt><dd>{{ f.context.app }}</dd>
                <dt>{{ 'Navigateur' | translate }}</dt><dd class="text-break">{{ f.browserName ?? f.context.browser ?? '—' }}</dd>
                <dt>{{ 'Langue' | translate }}</dt><dd>{{ f.context.language }}</dd>
                <dt>{{ 'Page' | translate }}</dt><dd class="text-break">{{ f.context.page ?? '—' }}</dd>
                @if (f.context.device; as d) {
                  <dt>{{ 'Appareil' | translate }}</dt>
                  <dd>
                    {{ d.id }}@if (summary(d); as known) { · {{ known }} }<br />
                    @if (d.online) { {{ 'En ligne' | translate }} } @else { {{ 'Hors ligne' | translate }} }
                    @if (d.cause) { · {{ d.cause }} }
                    @if (d.wifi !== null) { · Wi-Fi {{ d.wifi }} dBm }
                    @if (d.cardError) { <br />{{ d.cardError }} @if ((d.cardErrorCount ?? 1) > 1) { ({{ d.cardErrorCount }}) } }
                  </dd>
                }
                <dt>{{ 'Accès d\\'assistance' | translate }}</dt>
                <dd>
                  @if (f.assistanceOpen) {
                    <a [routerLink]="['/accounts', f.accountId]">{{ 'Ouvert : entrer depuis la fiche du compte' | translate }}</a>
                  } @else {
                    {{ 'Fermé' | translate }}
                  }
                </dd>
              </dl>
            </section>
          </div>
        </div>
      } @else if (!problem()) {
        <p class="text-secondary">{{ 'Chargement…' | translate }}</p>
      }
    </div>
  `,
})
export class HelpDetailPage {
  private readonly http = inject(HttpClient);
  private readonly dialogs = inject(Dialogs);
  private readonly toasts = inject(Toasts);

  /** L'identifiant de la demande, lu dans l'adresse. */
  readonly helpId = input.required<string>();

  protected readonly parentName = mark("Demandes d'aide");
  protected readonly maxText = helpMaxText;
  protected readonly summary = deviceSummary;
  private readonly resource = httpResource<HelpDetail>(liveRequest(() => `/api/help/${encodeURIComponent(this.helpId())}`));
  protected readonly found = latest(this.resource);
  protected readonly busy = signal(false);
  protected text = '';

  protected readonly heading = computed(() => {
    const f = this.found();
    return f ? t(helpSubjects[f.subject]) : t("Demande d'aide");
  });
  protected readonly state = computed(() => {
    const s = helpStates[this.found()?.state ?? 'waiting'];
    return { name: t(s.name), tone: s.tone };
  });
  /** Le rôle du client, écrit par Kiwibi tel qu'en base (« SuperAdministrator »). */
  protected readonly role = computed(() => {
    const code = this.found()?.context.role ?? '';
    const key = (code.charAt(0).toLowerCase() + code.slice(1)) as keyof typeof clientRoles;
    return clientRoles[key] ? t(clientRoles[key]) : code;
  });
  protected readonly created = computed(() => (this.found() ? dateTime(this.found()!.createdAt) : ''));
  protected readonly messages = computed(() =>
    (this.found()?.messages ?? []).map((m) => ({
      ...m,
      who: m.fromSupport ? t("{{name}}, de l'équipe Kiwibi", { name: m.authorName }) : m.authorName,
      when: dateTime(m.at),
    })),
  );
  protected readonly problem = computed(() => { const error = this.resource.error(); return error ? errorMessage(error) : null; });

  protected async reply(): Promise<void> {
    if (!this.text.trim()) {
      this.toasts.failure(t('Écrivez la réponse.'));
      return;
    }
    if (await this.act(`reply`, { text: this.text }, t('Réponse envoyée.'))) this.text = '';
  }

  protected async close(): Promise<void> {
    await this.dialogs.confirm(
      t('Fermer la demande'), t('Le client pourra la rouvrir en écrivant de nouveau.'), t('Fermer la demande'),
      () => this.act('close', {}, t('Demande fermée.')),
    );
  }

  protected assign(take: boolean): Promise<boolean> {
    return this.act(take ? 'take' : 'leave', {}, take ? t('Demande prise.') : t('Demande laissée.'));
  }

  private async act(action: string, body: object, done: string): Promise<boolean> {
    if (this.busy()) return false;
    this.busy.set(true);
    try {
      await firstValueFrom(this.http.post(`/api/help/${encodeURIComponent(this.helpId())}/${action}`, body));
      this.toasts.success(done);
      return true;
    } catch (error) {
      this.toasts.failure(errorMessage(error));
      return false;
    } finally {
      this.busy.set(false);
      this.resource.reload();
    }
  }
}
