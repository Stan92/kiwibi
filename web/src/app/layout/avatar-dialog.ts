import { TranslatePipe } from '@ngx-translate/core';
import { HttpClient } from '@angular/common/http';
import { Component, inject } from '@angular/core';
import { firstValueFrom } from 'rxjs';
import { toAvatar } from '../core/avatar';
import { Session } from '../core/session';
import { DialogBase } from '../shared/dialog-base';
import { DialogFrame } from '../shared/dialog-frame';
import { Face } from '../shared/face';
import { mark } from '../core/translation';

/** Choisir, remplacer ou supprimer sa photo de profil. */
@Component({
  imports: [TranslatePipe, DialogFrame, Face],
  template: `
    <kiwibi-dialog [heading]="'Votre photo' | translate" [label]="'Fermer' | translate" [closeOnly]="true" [error]="error()" [busy]="busy()" (save)="close()" (cancel)="close()">
      <div class="d-grid gap-3 text-center">
        @if (session.profile(); as me) {
          <kiwibi-face class="mx-auto" [person]="me" />
        }
        <div class="d-flex flex-wrap gap-2 justify-content-center">
          <input #file type="file" accept="image/*" hidden [attr.aria-label]="'Fichier de la photo' | translate" (change)="choose(file)" />
          <button type="button" class="btn btn-primary" [disabled]="busy()" (click)="file.click()">
            {{ session.profile()?.avatarAt ? (text.change | translate) : (text.choose | translate) }}
          </button>
          @if (session.profile()?.avatarAt) {
            <button type="button" class="btn btn-danger" [disabled]="busy()" (click)="remove()">
              <i class="bi bi-trash" aria-hidden="true"></i>&ngsp;{{ 'Supprimer' | translate }}
            </button>
          }
        </div>
        <p class="small text-secondary mb-0">{{ "Seul le milieu de l'image est gardé. Cette photo est visible des autres utilisateurs de votre compte." | translate }}</p>
      </div>
    </kiwibi-dialog>
  `,
})
export class AvatarDialog extends DialogBase {
  private readonly http = inject(HttpClient);
  protected readonly session = inject(Session);
  protected readonly text = { change: mark('Changer la photo'), choose: mark('Choisir une photo') };

  protected async choose(input: HTMLInputElement): Promise<void> {
    const file = input.files?.[0];
    if (!file) return;
    await this.run(async () => {
      await firstValueFrom(this.http.put('/api/me/avatar', await toAvatar(file)));
      await this.session.reload();
    });
    input.value = ''; // pour pouvoir reprendre le même fichier
  }

  protected remove(): Promise<void> {
    return this.run(async () => {
      await firstValueFrom(this.http.delete('/api/me/avatar'));
      await this.session.reload();
    });
  }
}
