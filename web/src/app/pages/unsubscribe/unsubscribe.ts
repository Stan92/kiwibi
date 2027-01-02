import { Location } from '@angular/common';
import { HttpClient } from '@angular/common/http';
import { Component, computed, inject, signal } from '@angular/core';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { TranslatePipe } from '@ngx-translate/core';
import { firstValueFrom } from 'rxjs';
import { errorMessage } from '../../core/errors';
import { t } from '../../core/translation';
import { Topic, topicNames } from '../account/notification-choices';
import { AuthCard } from '../auth/auth-card';

/** Ce que le lien a coupé : une catégorie, ou ce qui se règle à part. */
type List = Topic | 'bulletin' | 'readings';
const isTopic = (list: List | null): list is Topic => list !== null && list in topicNames;

/**
 * Ouverte par le lien « Ne plus recevoir ces e-mails » : coupe aussitôt cette liste, sans connexion, et propose de
 * revenir en arrière. Le jeton arrive après « # » : il ne va à aucun serveur avant que la page l'envoie.
 */
@Component({
  imports: [AuthCard, RouterLink, TranslatePipe],
  template: `
    <kiwibi-auth-card [heading]="'Ne plus recevoir ces e-mails' | translate" [error]="error()">
      @if (!token) {
        <p class="mb-0">{{ "Ce lien est incomplet. Choisissez ce que vous recevez dans « Mon compte »." | translate }}</p>
      } @else if (list(); as shown) {
        <div role="status">
          @if (back()) {
            <p>{{ 'Les e-mails « {{name}} » reviennent.' | translate: { name: name() } }}</p>
          } @else if (shown === 'bulletin') {
            <p>{{ 'Vous ne recevrez plus le bulletin.' | translate }}</p>
          } @else if (shown === 'readings') {
            <p>{{ 'Vous ne recevrez plus vos mesures par e-mail.' | translate }}</p>
          } @else {
            <p>{{ 'Vous ne recevrez plus les e-mails « {{name}} ».' | translate: { name: name() } }}</p>
            <p class="small text-secondary">{{ 'Les autres e-mails, et ceux sur votre compte et sa sécurité, continuent.' | translate }}</p>
          }
        </div>
        <div class="d-flex flex-wrap gap-2">
          @if (name() && !back()) {
            <button type="button" class="btn btn-outline-primary" [disabled]="busy()" (click)="undo()">{{ 'Annuler' | translate }}</button>
          }
          <a class="btn btn-primary" routerLink="/account" [queryParams]="{ tab: 'notifications' }">{{ 'Gérer mes choix' | translate }}</a>
        </div>
      } @else if (!error()) {
        <p class="mb-0" role="status">{{ 'Un instant…' | translate }}</p>
      }
    </kiwibi-auth-card>
  `,
})
export class Unsubscribe {
  private readonly http = inject(HttpClient);
  protected readonly token = inject(ActivatedRoute).snapshot.fragment || null;
  protected readonly list = signal<List | null>(null);
  protected readonly back = signal(false);
  protected readonly busy = signal(false);
  protected readonly error = signal<string | null>(null);
  /** Le nom de la catégorie coupée, dans la langue de la page. */
  protected readonly name = computed(() => {
    const list = this.list();
    return isTopic(list) ? t(topicNames[list].name) : '';
  });

  constructor() {
    // Le jeton ne reste pas dans l'historique du navigateur.
    inject(Location).replaceState('/unsubscribe');
    if (this.token) void this.send('/api/unsubscribe');
  }

  protected async undo(): Promise<void> {
    if (await this.send('/api/unsubscribe/undo')) this.back.set(true);
  }

  private async send(path: string): Promise<boolean> {
    this.busy.set(true);
    this.error.set(null);
    try {
      const done = await firstValueFrom(this.http.post<{ list: List }>(path, null, { params: { token: this.token! } }));
      this.list.set(done.list);
      return true;
    } catch (error) {
      this.error.set(errorMessage(error));
      return false;
    } finally {
      this.busy.set(false);
    }
  }
}
