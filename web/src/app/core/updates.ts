import { DOCUMENT, Injectable, inject } from '@angular/core';
import { NavigationStart, Router } from '@angular/router';
import { SwUpdate } from '@angular/service-worker';
import { filter, first, switchMap } from 'rxjs';

/**
 * L'application gardée par le navigateur est celle du dernier passage. Quand une version plus récente est prête,
 * elle remplace l'ancienne au prochain changement de page : rien de ce qui est en cours de saisie n'est perdu.
 */
@Injectable({ providedIn: 'root' })
export class Updates {
  private readonly updates = inject(SwUpdate);
  private readonly router = inject(Router);
  private readonly document = inject(DOCUMENT);

  watch(): void {
    if (!this.updates.isEnabled) return;
    this.updates.versionUpdates
      .pipe(
        filter((event) => event.type === 'VERSION_READY'),
        first(),
        switchMap(() => this.router.events.pipe(filter((event) => event instanceof NavigationStart), first())),
      )
      .subscribe((event) => this.document.location.assign((event as NavigationStart).url));
    // Une application installée reste ouverte des jours : elle regarde s'il y a du nouveau quand on y revient.
    this.document.addEventListener('visibilitychange', () => {
      if (this.document.visibilityState === 'visible') void this.updates.checkForUpdate().catch(() => false);
    });
  }
}
