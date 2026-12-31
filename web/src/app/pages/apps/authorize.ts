import { HttpClient } from '@angular/common/http';
import { Component, inject, signal } from '@angular/core';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import { AuthCard } from '../auth/auth-card';
import { Entry } from '../auth/entry';
import { t } from '../../core/translation';
import { TranslatePipe } from '@ngx-translate/core';

/** « host » : le site vers lequel la personne sera renvoyée. « allowed » : ouvert par le super administrateur. */
interface AppRequest {
  name: string;
  host: string;
  allowed: boolean;
}

/** Une application d'IA extérieure demande à lire Kiwibi : la personne accepte ou refuse, puis y retourne. */
@Component({
  imports: [AuthCard, RouterLink, TranslatePipe],
  template: `
    <kiwibi-auth-card [heading]="heading()" [error]="error()">
      @if (asked(); as app) {
        @if (app.allowed) {
          <p>{{ '{{name}} demande à lire ce que vous voyez dans Kiwibi :' | translate: { name: app.name } }}</p>
          <ul>
            <li>{{ 'vos lieux et vos appareils, leur état et leurs réglages ;' | translate }}</li>
            <li>{{ 'leurs mesures, leurs événements et leurs alertes.' | translate }}</li>
          </ul>
          <p>{{ 'Il ne pourra rien modifier ni commander. Vos photos, vos positions et les messages envoyés aux cartes ne lui sont jamais montrés. Vous pourrez retirer cet accès à tout moment dans « Mon compte ».' | translate }}</p>
          <p class="small text-secondary">
            {{ "Vous êtes connecté avec {{email}}. Vous serez renvoyé vers {{target}}. Si vous n'avez rien demandé, refusez." | translate: { email: session.profile()?.email, target: target(app.host) } }}
          </p>
          <button type="button" class="btn btn-primary w-100" [disabled]="busy()" (click)="answer(true)">{{ 'Autoriser' | translate }}</button>
          <button type="button" class="btn btn-plain w-100 mt-2" [disabled]="busy()" (click)="answer(false)">{{ 'Refuser' | translate }}</button>
        } @else {
          <p>
            @if (session.isSuper()) {
              {{ 'Les applications extérieures sont fermées pour ce compte. Ouvrez-les dans « Mon compte », puis recommencez depuis {{name}}.' | translate: { name: app.name } }}
            } @else {
              {{ 'Les applications extérieures sont fermées pour ce compte. Son super administrateur peut les ouvrir dans « Mon compte ».' | translate }}
            }
          </p>
          <a class="btn btn-primary w-100" [routerLink]="session.isSuper() ? '/account' : '/'" [queryParams]="session.isSuper() ? { tab: 'apps' } : {}">@if (session.isSuper()) { {{ 'Ouvrir mon compte' | translate }} } @else { {{ 'Ouvrir Kiwibi' | translate }} }</a>
        }
      } @else if (busy()) {
        <p class="mb-0" role="status">{{ 'Chargement…' | translate }}</p>
      } @else {
        <a class="btn btn-primary w-100" routerLink="/">{{ 'Ouvrir Kiwibi' | translate }}</a>
      }
    </kiwibi-auth-card>
  `,
})
export class Authorize extends Entry {
  private readonly http = inject(HttpClient);
  private readonly query = inject(ActivatedRoute).snapshot.queryParamMap;

  /** Tel que l'application l'a écrit dans l'adresse : le serveur seul juge s'il est acceptable. */
  private readonly request = {
    clientId: this.query.get('client_id'), redirectUri: this.query.get('redirect_uri'), responseType: this.query.get('response_type'),
    codeChallenge: this.query.get('code_challenge'), codeChallengeMethod: this.query.get('code_challenge_method'),
    resource: this.query.get('resource'), state: this.query.get('state'),
  };
  protected readonly asked = signal<AppRequest | null>(null);

  constructor() {
    super();
    void this.run(async () => this.asked.set(await firstValueFrom(this.http.post<AppRequest>('/api/apps/request', this.request))));
  }

  protected heading(): string {
    const app = this.asked();
    return app ? t('Relier {{name}}', { name: app.name }) : t('Relier une application');
  }

  /** Un programme de ce poste n'a pas de nom de site à montrer. */
  protected target(host: string): string {
    return host === 'localhost' || host === '127.0.0.1' ? t('un programme de cet ordinateur') : host;
  }

  protected answer(accepted: boolean): Promise<void> {
    return this.run(async () => {
      const { url } = await firstValueFrom(this.http.post<{ url: string }>('/api/apps/answer', { request: this.request, accepted }));
      location.assign(url);
    });
  }
}
