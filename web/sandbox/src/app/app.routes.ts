import { Routes } from '@angular/router';
import { mark } from '@kiwibi/core/translation';

/** Les titres sont des clés, traduits par PageTitle (@kiwibi/core/page-title.ts). */
export const routes: Routes = [
  { path: '', pathMatch: 'full', title: mark('Bac à sable - Kiwibi'), loadComponent: () => import('./pages/home').then((m) => m.Home) },
  { path: 'enter', title: mark('Bac à sable - Kiwibi'), loadComponent: () => import('./pages/enter').then((m) => m.Enter) },
  { path: 'space', title: mark("Mon espace d'essai - Kiwibi"), loadComponent: () => import('./pages/space-page').then((m) => m.SpacePage) },
  { path: '**', redirectTo: '' },
];

