import { HttpClient } from '@angular/common/http';
import { Component, computed, inject, signal } from '@angular/core';
import { Router } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import { saveFile } from '../../core/download';
import { fileError } from '../../core/errors';
import { SandboxExit } from '../../core/sandbox-exit';
import { Session } from '../../core/session';
import { Dialogs } from '../../shared/dialogs';
import { PasswordDialog } from '../../shared/password-dialog';
import { t } from '../../core/translation';
import { TranslatePipe } from '@ngx-translate/core';

/** Emporter ses données, ou tout effacer. */
@Component({
  imports: [TranslatePipe],
  selector: 'kiwibi-my-data',
  host: { class: 'card', role: 'region', 'aria-labelledby': 'my-data-title' },
  template: `
    <div class="card-header kb-head"><h2 class="h3 mb-0" id="my-data-title">{{ 'Mes données' | translate }}</h2></div>
    <div class="card-body pt-0">
      <!-- Un espace d'essai n'a rien à emporter, et son visiteur n'a pas de mot de passe. -->
      @if (session.sandbox()) {
        <p>{{ "Votre espace d'essai est effacé tout seul à la date annoncée en haut de la page. Vous pouvez l'effacer dès maintenant." | translate }}</p>
        <button type="button" class="btn btn-danger" (click)="sandboxExit.erase()">
          <i class="bi bi-trash me-2" aria-hidden="true"></i>{{ 'Effacer mon espace' | translate }}
        </button>
      } @else {
      <p>{{ exportText() }}</p>
      <button type="button" class="btn btn-plain" (click)="export()">
        <i class="bi bi-download me-2" aria-hidden="true"></i>{{ 'Exporter mes données' | translate }}
      </button>
      <div role="status">
        @if (exported()) {
          <p class="mt-3 mb-0"><i class="bi bi-check-lg me-1" aria-hidden="true"></i>{{ "L'archive est enregistrée dans vos téléchargements." | translate }}</p>
        }
      </div>
      <hr />
      <p>{{ deleteText() }} <strong>{{ "C'est définitif." | translate }}</strong></p>
      <button type="button" class="btn btn-danger" (click)="remove()">
        <i class="bi bi-trash me-2" aria-hidden="true"></i>{{ 'Supprimer mon compte' | translate }}
      </button>
      }
    </div>
  `,
})
export class MyData {
  private readonly http = inject(HttpClient);
  private readonly dialogs = inject(Dialogs);
  private readonly router = inject(Router);
  protected readonly session = inject(Session);
  protected readonly sandboxExit = inject(SandboxExit);

  protected readonly exported = signal(false);
  /** Entre guillemets qui ne se détachent pas du nom en fin de ligne. */
  private readonly account = computed(() => `«\u00a0${this.session.profile()?.accountName ?? ''}\u00a0»`);
  protected readonly exportText = computed(() =>
    this.session.isSuper()
      ? t('Une archive ZIP de tout le compte {{account}} : lieux, appareils, mesures, événements, commandes, alertes, photos et utilisateurs.', { account: this.account() })
      : t('Une archive ZIP de votre profil et de ce que vous voyez de {{account}} : lieux, appareils, mesures, événements, commandes, alertes et photos.', { account: this.account() }),
  );
  protected readonly deleteText = computed(() =>
    this.session.isSuper()
      ? t('Supprimer votre compte efface {{account}} en entier : ses lieux, ses appareils et tout leur historique, les photos, et tous ses utilisateurs. Les cartes ne pourront plus se connecter.', { account: this.account() })
      : t('Supprimer votre compte retire votre accès à {{account}} et efface ce que Kiwibi garde sur vous. Les appareils et leur historique restent à ceux qui les gèrent.', { account: this.account() }),
  );

  protected async export(): Promise<void> {
    this.exported.set(false);
    const dialog = await this.dialogs.open(PasswordDialog, {
      heading: t('Exporter mes données'), label: t('Exporter'),
      text: t("L'archive peut contenir des photos de chez vous : gardez-la en lieu sûr. La préparer peut prendre un moment."),
      action: async (password) => {
        const archive = await firstValueFrom(this.http.post('/api/me/export', { password }, { responseType: 'blob' }))
          .catch(async (error) => { throw await fileError(error); });
        saveFile(archive, `kiwibi-${new Date().toLocaleDateString('sv')}.zip`);
      },
    });
    this.exported.set(dialog.done);
  }

  protected async remove(): Promise<void> {
    const dialog = await this.dialogs.open(PasswordDialog, {
      heading: t('Supprimer mon compte'), label: t('Supprimer définitivement'), danger: true,
      text: t('{{text}} Rien ne pourra être récupéré.', { text: this.deleteText() }),
      pledge: this.session.isSuper() ? t('Je veux tout effacer, pour moi et pour les autres utilisateurs.') : t('Je veux supprimer mon compte.'),
      action: (password) => firstValueFrom(this.http.post('/api/me/delete', { password })),
    });
    if (!dialog.done) return;
    this.session.forget();
    await this.router.navigate(['/login'], { queryParams: { deleted: 1 } });
  }
}
