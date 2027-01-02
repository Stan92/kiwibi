import { HttpClient, httpResource } from '@angular/common/http';
import { Component, computed, inject } from '@angular/core';
import { TranslatePipe } from '@ngx-translate/core';
import { firstValueFrom } from 'rxjs';
import { toLogo } from '../../core/avatar';
import { mark, t } from '../../core/translation';
import { privateImage } from '../../shared/private-image';
import { Outcome, Sending } from './sending';

/** Le logo du compte, en première page des rapports PDF. Réservé au super administrateur, comme le nom du compte. */
@Component({
  selector: 'kiwibi-account-logo',
  imports: [Outcome, TranslatePipe],
  host: { class: 'card', role: 'region', 'aria-labelledby': 'logo-title' },
  template: `
    <div class="card-header kb-head"><h2 class="h3 mb-0" id="logo-title">{{ 'Logo de vos rapports' | translate }}</h2></div>
    <div class="card-body pt-0">
      <p>{{ 'Il remplace celui de Kiwibi en première page des rapports PDF.' | translate }}</p>
      @if (logo.source(); as source) {
        <img class="kb-account-logo mb-3" [class.light]="light()" [src]="source" [alt]="'Votre logo' | translate" />
      }
      <kiwibi-outcome [error]="sending.error()" [done]="sending.done()" />
      <div class="d-flex flex-wrap gap-2">
        <input #file type="file" accept="image/png,image/jpeg,image/webp" hidden [attr.aria-label]="'Fichier du logo' | translate" (change)="choose(file)" />
        <button type="button" class="btn btn-primary" [disabled]="sending.busy() || !resource.hasValue()" (click)="file.click()">
          {{ at() ? (text.change | translate) : (text.choose | translate) }}
        </button>
        @if (at()) {
          <button type="button" class="btn btn-danger" [disabled]="sending.busy()" (click)="remove()">
            <i class="bi bi-trash" aria-hidden="true"></i>&ngsp;{{ 'Supprimer' | translate }}
          </button>
        }
      </div>
    </div>
  `,
})
export class AccountLogo {
  private readonly http = inject(HttpClient);
  protected readonly resource = httpResource<{ at: string | null; light: boolean }>(() => '/api/account/logo');
  protected readonly sending = new Sending();
  protected readonly text = { change: mark('Changer le logo'), choose: mark('Choisir un logo') };
  protected readonly at = computed(() => (this.resource.hasValue() ? this.resource.value().at : null));
  protected readonly light = computed(() => this.resource.hasValue() && this.resource.value().light);
  /** La date change l'adresse : la nouvelle image remplace aussitôt l'ancienne. */
  protected readonly logo = privateImage(() => (this.at() ? `/api/account/logo/image?at=${encodeURIComponent(this.at()!)}` : undefined));

  protected async choose(input: HTMLInputElement): Promise<void> {
    const file = input.files?.[0];
    if (!file) return;
    await this.sending.run(async () => {
      await firstValueFrom(this.http.put('/api/account/logo', await toLogo(file)));
      this.resource.reload();
    }, t('Logo enregistré.'));
    input.value = ''; // pour pouvoir reprendre le même fichier
  }

  protected remove(): Promise<void> {
    return this.sending.run(async () => {
      await firstValueFrom(this.http.delete('/api/account/logo'));
      this.resource.reload();
    }, t('Logo supprimé.'));
  }
}
