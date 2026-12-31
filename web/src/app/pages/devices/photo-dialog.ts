import { HttpClient } from '@angular/common/http';
import { Component, inject } from '@angular/core';
import { Router } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import { TranslatePipe } from '@ngx-translate/core';
import { Session } from '../../core/session';
import { DialogBase } from '../../shared/dialog-base';
import { DialogFrame } from '../../shared/dialog-frame';
import { PhotoImage } from './photo-image';

/** Une photo en grand. « removal » : sa suppression est demandée ; « done » : l'avis sur la photo a changé. */
@Component({
  imports: [DialogFrame, PhotoImage, TranslatePipe],
  template: `
    <kiwibi-dialog [heading]="name" [label]="'Fermer' | translate" [closeOnly]="true" [error]="error()" [busy]="busy()" (save)="close()" (cancel)="close()">
      <kiwibi-photo [photo]="photo" [description]="name + ', ' + detail" />
      <div class="d-flex flex-wrap align-items-center justify-content-between gap-2 mt-3">
        <span class="text-secondary">{{ detail }}</span>
        <div class="d-flex flex-wrap gap-2">
          @if (at) {
            <button type="button" class="btn btn-plain" (click)="replay()"><i class="bi bi-clock-history" aria-hidden="true"></i> {{ 'Revoir ce moment' | translate }}</button>
          }
          @if (refuted !== null && session.member()) {
            <button type="button" class="btn btn-plain" [disabled]="busy()" (click)="say(!refuted)">
              <i class="bi" [class]="refuted ? 'bi-person-check' : 'bi-person-x'" aria-hidden="true"></i>
              @if (refuted) { {{ "C'est bien une personne" | translate }} } @else { {{ "Ce n'est pas une personne" | translate }} }
            </button>
          }
          @if (session.canManage() && session.member()) {
            <button type="button" class="btn btn-danger" (click)="removal = true; close()">
              <i class="bi bi-trash" aria-hidden="true"></i> {{ 'Supprimer' | translate }}
            </button>
          }
        </div>
      </div>
    </kiwibi-dialog>
  `,
})
export class PhotoDialog extends DialogBase {
  private readonly http = inject(HttpClient);
  private readonly router = inject(Router);
  protected readonly session = inject(Session);
  photo = '';
  name = '';
  detail = '';
  /** L'avis déjà donné sur une détection de personne ; null : la photo n'en est pas une. */
  refuted: boolean | null = null;
  removal = false;
  /** De quoi revoir toute la maison à cet instant. */
  device = '';
  at = '';

  protected replay(): void {
    this.close();
    void this.router.navigate(['/moments'], { queryParams: { device: this.device, at: this.at } });
  }

  /** Dit que l'IA de la carte s'est trompée, ou revient sur cet avis. La liste servira à mesurer ses erreurs. */
  protected say(refuted: boolean): Promise<void> {
    return this.run(() => firstValueFrom(this.http.put(`/api/photos/${this.photo}/opinion`, { refuted })));
  }
}
