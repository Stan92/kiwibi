import { Routes } from '@angular/router';
import { mark } from '@kiwibi/core/translation';
import { signedIn, signedOut, superAdministrator } from './core/session';
import { Shell } from './layout/shell';

/** Les titres sont des clés, traduits par PageTitle (@kiwibi/core/page-title.ts). */
export const routes: Routes = [
  { path: 'login', canActivate: [signedOut], loadComponent: () => import('./pages/login').then((m) => m.Login) },
  { path: 'acces', loadComponent: () => import('./pages/access').then((m) => m.Access) },
  { path: 'forgotten-password', canActivate: [signedOut], loadComponent: () => import('./pages/forgotten').then((m) => m.Forgotten) },
  {
    path: '',
    component: Shell,
    canActivate: [signedIn],
    children: [
      { path: '', pathMatch: 'full', redirectTo: 'dashboard' },
      { path: 'dashboard', title: mark('Tableau de bord'), loadComponent: () => import('./pages/dashboard').then((m) => m.Dashboard) },
      { path: 'accounts', title: mark('Comptes clients'), loadComponent: () => import('./pages/accounts').then((m) => m.Accounts) },
      { path: 'announcements', title: mark('Annonces'), loadComponent: () => import('./pages/announcements/announcements-page').then((m) => m.AnnouncementsPage) },
      { path: 'questions', title: mark('Questions sans réponse'), loadComponent: () => import('./pages/questions/questions-page').then((m) => m.QuestionsPage) },
      { path: 'catalog', title: mark('Catalogue'), loadComponent: () => import('./pages/catalog/catalog-page').then((m) => m.CatalogPage) },
      { path: 'invitations', title: mark('Invitations'), loadComponent: () => import('./pages/invitations').then((m) => m.Invitations) },
      { path: 'map', title: mark('Carte des clients'), loadComponent: () => import('./pages/map').then((m) => m.MapPage) },
      { path: 'fleet', title: mark('État du parc'), loadComponent: () => import('./pages/fleet').then((m) => m.FleetPage) },
      {
        path: 'accounts/:accountId', title: mark('Compte client'),
        loadComponent: () => import('./pages/account/account-page').then((m) => m.AccountDetailPage),
      },
      { path: 'help', title: mark("Demandes d'aide"), loadComponent: () => import('./pages/help/help-page').then((m) => m.HelpPage) },
      { path: 'help/:helpId', title: mark("Demande d'aide"), loadComponent: () => import('./pages/help/help-detail').then((m) => m.HelpDetailPage) },
      { path: 'journal', title: mark('Journal'), loadComponent: () => import('./pages/journal').then((m) => m.JournalPage) },
      { path: 'account', title: mark('Mon compte'), loadComponent: () => import('./pages/account').then((m) => m.Account) },
      {
        path: 'service', title: mark('État du service'), canActivate: [superAdministrator],
        loadComponent: () => import('./pages/service').then((m) => m.Service),
      },
      {
        path: 'settings', title: mark('@settings'), canActivate: [superAdministrator],
        loadComponent: () => import('./pages/settings').then((m) => m.Settings),
      },
      {
        path: 'operators', title: mark('Collaborateurs'), canActivate: [superAdministrator],
        loadComponent: () => import('./pages/operators').then((m) => m.Operators),
      },
    ],
  },
  { path: '**', redirectTo: '' },
];
