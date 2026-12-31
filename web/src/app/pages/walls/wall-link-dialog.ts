import { Component, computed } from '@angular/core';
import { TranslatePipe } from '@ngx-translate/core';
import { dateTime } from '../../core/format';
import { WallLink, wallAddress, wallHome } from '../../core/walls';
import { CopyField } from '../../shared/copy-field';
import { DialogBase } from '../../shared/dialog-base';
import { DialogFrame } from '../../shared/dialog-frame';
import { QrCode } from '../../shared/qr-code';
import { WallInstall } from '../wall/wall-install';

/**
 * Le code d'un écran, à scanner ou à taper sur la tablette : montré une seule fois, valable 15 minutes. Fenêtre large :
 * sur grand écran, la marche à suivre pour l'installer se range à droite du QR code.
 */
@Component({
  imports: [CopyField, DialogFrame, QrCode, TranslatePipe, WallInstall],
  template: `
    <kiwibi-dialog
      [heading]="'Relier « {{name}} »' | translate: { name }"
      [label]="'Terminé' | translate"
      [closeOnly]="true"
      (save)="close()"
      (cancel)="close()"
    >
      <div class="kb-link-columns">
        <div>
          <div class="kb-scan mb-3">
            <kiwibi-qr [text]="address()" [label]="'QR code à scanner' | translate" />
            <div>
              <p class="small text-secondary mb-1">
                {{ 'Code à taper sur la tablette' | translate }}
              </p>
              <p class="kb-link-code mb-1">{{ link.code }}</p>
              <p class="small text-secondary mb-0">
                {{
                  "Valable jusqu'à {{time}}, une seule fois. La tablette reliée avant est coupée."
                    | translate: { time: until() }
                }}
              </p>
            </div>
          </div>
          <kiwibi-copy
            class="d-block mb-3"
            fieldId="wall-link"
            [label]="'Lien à ouvrir sur la tablette' | translate"
            [value]="address()"
          />
        </div>
        <div>
          <h2 class="h6">{{ 'Installer l’écran sur la tablette' | translate }}</h2>
          <p class="small text-secondary">
            {{
              'Installé sur l’écran d’accueil, il s’ouvre en plein écran, sans barre ni bouton pour en sortir.'
                | translate
            }}
          </p>
          <kiwibi-wall-install [address]="home" />
        </div>
      </div>
    </kiwibi-dialog>
  `,
})
export class WallLinkDialog extends DialogBase {
  name = '';
  link!: WallLink;

  protected readonly home = wallHome();
  protected readonly address = computed(() => wallAddress(this.link.code));
  protected readonly until = computed(() => dateTime(this.link.expiresAt));
}
