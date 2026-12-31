import { inject } from '@angular/core';
import { CanActivateFn, Router } from '@angular/router';
import { Session } from './session';

/** Une tablette d'écran mural n'a que sa page, un invité de passage aussi. */
const toWall = () => {
  const session = inject(Session);
  return session.wall() ? inject(Router).createUrlTree(['/wall']) : session.pass() ? inject(Router).createUrlTree(['/pass']) : null;
};

export const signedIn: CanActivateFn = (_, state) =>
  inject(Session).signedIn() || toWall() ||
  inject(Router).createUrlTree(['/login'], { queryParams: { returnUrl: state.url } });

/** L'écran des utilisateurs : le serveur le refuse aussi aux simples utilisateurs. */
export const manager: CanActivateFn = () =>
  (inject(Session).canManage() && inject(Session).member()) || inject(Router).createUrlTree(['/']);

/** Un administrateur, ou une assistance qui peut modifier le compte. */
export const administrator: CanActivateFn = () =>
  inject(Session).canManage() || inject(Router).createUrlTree(['/']);

/** Ce que le super administrateur est seul à faire. */
export const superAdministrator: CanActivateFn = () =>
  inject(Session).isSuper() || inject(Router).createUrlTree(['/']);

/** « Mon compte » : pas pendant une assistance, le serveur le refuse aussi. */
export const member: CanActivateFn = () =>
  inject(Session).member() || inject(Router).createUrlTree(['/']);

export const signedOut: CanActivateFn = () =>
  toWall() ?? (!inject(Session).signedIn() || inject(Router).createUrlTree(['/']));
