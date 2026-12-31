import { Location } from '@angular/common';
import { Component, inject } from '@angular/core';
import { ActivatedRoute } from '@angular/router';
import { TranslatePipe } from '@ngx-translate/core';
import { connectCode } from '../../core/connect';
import { CopyField } from '../../shared/copy-field';
import { AuthCard } from '../auth/auth-card';

/**
 * Ouverte en scannant le QR code d'une nouvelle carte : montre son code de connexion, à coller dans la page de
 * réglages de la carte. Le code arrive après « # » et ne va pas plus loin que ce téléphone.
 */
@Component({
  imports: [AuthCard, CopyField, TranslatePipe],
  template: `
    <kiwibi-auth-card [heading]="'Code de connexion' | translate">
      @if (code) {
        <p>{{ 'Copiez ce code, puis collez-le dans la page de réglages de votre carte, à la ligne « Kiwibi ».' | translate }}</p>
        <kiwibi-copy fieldId="connect-code" [label]="'Code de connexion' | translate" [value]="code" />
        <p class="small text-secondary mt-3 mb-0">{{ "Il n'est pas gardé : si vous fermez cette page, scannez de nouveau le QR code." | translate }}</p>
      } @else {
        <p class="mb-0">{{ "Cette page s'ouvre en scannant le QR code affiché par Kiwibi quand on ajoute un appareil." | translate }}</p>
      }
    </kiwibi-auth-card>
  `,
})
export class Connect {
  protected readonly code = connectCode(inject(ActivatedRoute).snapshot.fragment);

  constructor() {
    // La clé ne reste pas dans l'historique du navigateur.
    inject(Location).replaceState('/connect');
  }
}
