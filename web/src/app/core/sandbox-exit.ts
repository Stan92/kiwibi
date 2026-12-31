import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Router } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import { Dialogs } from '../shared/dialogs';
import { Session } from './session';
import { t } from './translation';

/**
 * Effacer son espace d'essai depuis Kiwibi : une confirmation, sans mot de passe (le visiteur n'en a pas), puis retour
 * au bac à sable, qui l'apprend de Kiwibi.
 */
@Injectable({ providedIn: 'root' })
export class SandboxExit {
  private readonly http = inject(HttpClient);
  private readonly dialogs = inject(Dialogs);
  private readonly router = inject(Router);
  private readonly session = inject(Session);

  async erase(): Promise<void> {
    const back = this.session.profile()?.sandboxUrl;
    const done = await this.dialogs.confirm(
      t('Effacer mon espace'),
      t("Votre espace d'essai est effacé tout de suite, avec ses cartes, ses mesures et tout ce que vous y avez fait. Rien ne pourra être récupéré."),
      t('Effacer maintenant'),
      () => firstValueFrom(this.http.post('/api/me/delete', {})),
    );
    if (!done) return;
    this.session.forget();
    if (back) location.href = back;
    else await this.router.navigate(['/login']);
  }
}
