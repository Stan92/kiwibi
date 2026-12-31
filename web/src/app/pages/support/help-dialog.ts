import { HttpClient, httpResource } from '@angular/common/http';
import { Component, OnInit, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { TranslatePipe } from '@ngx-translate/core';
import { firstValueFrom } from 'rxjs';
import { HelpContext, HelpSubject, HelpThread, deviceSummary, helpMaxText, helpSubjects } from '../../core/help';
import { latest } from '../../core/latest';
import { Device } from '../../core/models';
import { PageError } from '../../core/errors';
import { Session } from '../../core/session';
import { t } from '../../core/translation';
import { DialogBase } from '../../shared/dialog-base';
import { DialogFrame } from '../../shared/dialog-frame';
import { ScreenshotPicker } from '../../shared/screenshot-picker';

/** « Nouvelle demande » : le sujet, l'appareil concerné, le message, une capture, et ce qui part avec. */
@Component({
  imports: [FormsModule, DialogFrame, ScreenshotPicker, TranslatePipe],
  template: `
    <kiwibi-dialog
      [heading]="'Écrire au support' | translate" [label]="'Envoyer' | translate" [busy]="busy()" [error]="error()"
      (save)="send()" (cancel)="close()"
    >
      <div class="row g-4">
        <div class="col-lg-7">
          <label class="form-label" for="help-subject">{{ 'Sujet' | translate }}</label>
          <select id="help-subject" class="form-select mb-3" name="subject" [(ngModel)]="subject">
            @for (choice of subjects; track choice.code) {
              <option [ngValue]="choice.code">{{ choice.name | translate }}</option>
            }
          </select>
          <label class="form-label" for="help-device">{{ 'Appareil concerné' | translate }}</label>
          <select id="help-device" class="form-select mb-3" name="device" [ngModel]="device()" (ngModelChange)="device.set($event)">
            <option [ngValue]="null">{{ 'Aucun en particulier' | translate }}</option>
            @for (choice of devices(); track choice.id) {
              <option [ngValue]="choice.id">{{ choice.name }}</option>
            }
          </select>
          <label class="form-label" for="help-text">{{ 'Votre message' | translate }}</label>
          <textarea
            id="help-text" class="form-control" name="text" rows="6" [maxlength]="maxText" [(ngModel)]="text"
            [attr.aria-describedby]="'help-count'"
          ></textarea>
          <div id="help-count" class="form-text text-end">{{ text.length }} / {{ maxText }}</div>
          <p class="form-label mt-2 mb-1">{{ 'Capture d\\'écran (facultative)' | translate }}</p>
          <kiwibi-screenshot-picker [label]="'Capture d\\'écran (facultative)' | translate" [(image)]="image" />
          @if (session.isSuper()) {
            <div class="form-check mt-3">
              <input id="help-assistance" type="checkbox" class="form-check-input" name="assistance" [(ngModel)]="assistance" />
              <label class="form-check-label" for="help-assistance">
                {{ 'Ouvrir aussi l\\'accès d\\'assistance pendant 24 heures, en lecture seule' | translate }}
              </label>
            </div>
            @if (assistance) {
              <label class="form-label mt-2" for="help-password">{{ 'Votre mot de passe Kiwibi' | translate }}</label>
              <input id="help-password" type="password" class="form-control" name="password" autocomplete="current-password" [(ngModel)]="password" />
            }
          }
        </div>
        <div class="col-lg-5">
          <h3 class="h6">{{ 'Ce qui part avec votre message' | translate }}</h3>
          <p class="small text-secondary">{{ 'Pour que l\\'équipe comprenne sans vous poser de questions. Rien d\\'autre n\\'est envoyé.' | translate }}</p>
          @if (context(); as c) {
            <dl class="kb-help-context small mb-0">
              <dt>{{ 'Version de Kiwibi' | translate }}</dt><dd>{{ c.app }}</dd>
              <dt>{{ 'Navigateur' | translate }}</dt><dd class="text-break">{{ c.browser ?? '—' }}</dd>
              <dt>{{ 'Page' | translate }}</dt><dd>{{ c.page ?? '—' }}</dd>
              @if (c.device; as d) {
                <dt>{{ 'Appareil' | translate }}</dt>
                <dd>
                  @if (summary(d); as known) { {{ known }}<br /> }
                  @if (d.online) { {{ 'En ligne' | translate }} } @else { {{ 'Hors ligne' | translate }} }
                  @if (d.cause) { · {{ d.cause }} }
                  @if (d.wifi !== null) { · Wi-Fi {{ d.wifi }} dBm }
                  @if (d.cardError) { <br />{{ d.cardError }} }
                </dd>
              }
            </dl>
          }
        </div>
      </div>
    </kiwibi-dialog>
  `,
})
export class HelpDialog extends DialogBase implements OnInit {
  private readonly http = inject(HttpClient);
  protected readonly session = inject(Session);

  /** L'appareil choisi d'avance (« Écrire au support » sur la fiche d'un appareil), donné à l'ouverture. */
  preset: string | null = null;
  subject: HelpSubject = 'other';
  protected readonly device = signal<string | null>(null);
  /** La demande créée, pour l'ouvrir ensuite. */
  created: HelpThread | null = null;

  protected readonly subjects = (Object.keys(helpSubjects) as HelpSubject[]).map((code) => ({ code, name: helpSubjects[code] }));
  protected readonly maxText = helpMaxText;
  protected readonly summary = deviceSummary;
  protected text = '';
  protected assistance = false;
  protected password = '';
  protected readonly image = signal<string | null>(null);

  // La page d'où vient la personne, sans ce qui suit « ? » ni « # ».
  private readonly page = location.pathname;
  private readonly deviceList = latest(httpResource<Device[]>(() => '/api/map/devices'));
  protected readonly devices = computed(() => [...(this.deviceList() ?? [])].sort((a, b) => a.name.localeCompare(b.name)));
  private readonly contextResource = httpResource<HelpContext>(() => ({
    url: '/api/help/context', params: { page: this.page, ...(this.device() ? { device: this.device()! } : {}) } as Record<string, string>,
  }));
  protected readonly context = latest(this.contextResource);

  ngOnInit(): void {
    this.device.set(this.preset);
  }

  protected send(): Promise<void> {
    return this.run(async () => {
      if (!this.text.trim()) throw new PageError(t('Écrivez votre message.'));
      this.created = await firstValueFrom(this.http.post<HelpThread>('/api/help', {
        subject: this.subject, deviceId: this.device(), text: this.text, image: this.image(), page: this.page,
        assistance: this.assistance, password: this.assistance ? this.password : null,
      }));
    });
  }
}
