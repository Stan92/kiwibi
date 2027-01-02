import { Routes } from '@angular/router';
import { administrator, manager, member, signedIn, signedOut, superAdministrator } from './core/guards';
import type { ScenarioEditor } from './pages/automations/scenario-editor';
import type { WallEditor } from './pages/walls/wall-editor';
import { mark } from './core/translation';

export const routes: Routes = [
  {
    path: 'login',
    title: mark('Connexion - Kiwibi'),
    canActivate: [signedOut],
    loadComponent: () => import('./pages/auth/login').then((m) => m.Login),
  },
  {
    path: 'register',
    title: mark('Créer un compte - Kiwibi'),
    canActivate: [signedOut],
    loadComponent: () => import('./pages/auth/register').then((m) => m.Register),
  },
  {
    path: 'invitation',
    title: mark('Invitation - Kiwibi'),
    loadComponent: () => import('./pages/auth/invitation').then((m) => m.Invitation),
  },
  {
    path: 'forgotten-password',
    title: mark('Mot de passe oublié - Kiwibi'),
    canActivate: [signedOut],
    loadComponent: () => import('./pages/auth/forgotten-password').then((m) => m.ForgottenPassword),
  },
  {
    path: 'reset-password',
    title: mark('Nouveau mot de passe - Kiwibi'),
    loadComponent: () => import('./pages/auth/reset-password').then((m) => m.ResetPassword),
  },
  {
    path: 'confirm-account',
    title: mark('Terminer votre inscription - Kiwibi'),
    loadComponent: () => import('./pages/auth/confirm-account').then((m) => m.ConfirmAccount),
  },
  {
    path: 'confirm-email',
    title: mark('Votre adresse e-mail - Kiwibi'),
    loadComponent: () => import('./pages/auth/confirm-email').then((m) => m.ConfirmEmail),
  },
  {
    path: 'assistance',
    title: mark('Assistance - Kiwibi'),
    loadComponent: () => import('./pages/auth/assistance-entry').then((m) => m.AssistanceEntry),
  },
  {
    path: 'sandbox',
    title: mark("Espace d'essai - Kiwibi"),
    loadComponent: () => import('./pages/auth/sandbox-entry').then((m) => m.SandboxEntry),
  },
  {
    path: 'wall',
    title: mark('Écran mural - Kiwibi'),
    loadComponent: () => import('./pages/wall/wall').then((m) => m.WallPage),
  },
  {
    path: 'pass',
    title: mark('Accès de passage - Kiwibi'),
    loadComponent: () => import('./pages/pass/pass').then((m) => m.PassPage),
  },
  {
    path: 'unsubscribe',
    title: mark('Ne plus recevoir ces e-mails - Kiwibi'),
    loadComponent: () => import('./pages/unsubscribe/unsubscribe').then((m) => m.Unsubscribe),
  },
  {
    path: 'connect',
    title: mark('Code de connexion - Kiwibi'),
    loadComponent: () => import('./pages/connect/connect').then((m) => m.Connect),
  },
  {
    path: 'authorize',
    title: mark('Relier une application - Kiwibi'),
    canActivate: [signedIn],
    loadComponent: () => import('./pages/apps/authorize').then((m) => m.Authorize),
  },
  {
    path: '',
    canActivate: [signedIn],
    loadComponent: () => import('./layout/shell').then((m) => m.Shell),
    children: [
      {
        path: 'dashboard',
        title: mark('Accueil - Kiwibi'),
        loadComponent: () => import('./pages/dashboard/dashboard').then((m) => m.Dashboard),
      },
      {
        path: 'fleet',
        title: mark('État du parc - Kiwibi'),
        loadComponent: () => import('./pages/fleet/fleet').then((m) => m.FleetPage),
      },
      {
        path: 'help',
        title: mark('Aide - Kiwibi'),
        loadComponent: () => import('./pages/guides/guides').then((m) => m.GuidesPage),
      },
      {
        path: 'help/device',
        title: mark('Un appareil - Kiwibi'),
        loadComponent: () => import('./pages/compatible/compatible').then((m) => m.CompatiblePage),
      },
      {
        path: 'help/:guide',
        title: mark('Guide - Kiwibi'),
        loadComponent: () => import('./pages/guides/guide').then((m) => m.GuidePage),
      },
      {
        path: 'problems',
        title: mark('Journal des pannes - Kiwibi'),
        loadComponent: () => import('./pages/problems/problems').then((m) => m.Problems),
      },
      {
        path: 'devices',
        title: mark('Appareils - Kiwibi'),
        loadComponent: () => import('./pages/devices/devices').then((m) => m.Devices),
      },
      {
        // L'ancienne page « Ranger mes appareils » est un onglet de la liste.
        path: 'devices/rooms',
        redirectTo: '/devices?tab=rooms',
      },
      {
        path: 'rooms',
        title: mark('Pièces - Kiwibi'),
        canActivate: [superAdministrator],
        loadComponent: () => import('./pages/rooms/rooms').then((m) => m.RoomsPage),
      },
      {
        path: 'machines/new',
        title: mark('Ajouter une machine - Kiwibi'),
        loadComponent: () => import('./pages/machines/machine').then((m) => m.MachinePage),
      },
      {
        path: 'machines/:id/controls',
        title: mark('Commander la machine - Kiwibi'),
        loadComponent: () => import('./pages/machines/machine-controls').then((m) => m.MachineControls),
      },
      {
        path: 'machines/:id',
        title: mark('Machine - Kiwibi'),
        loadComponent: () => import('./pages/machines/machine').then((m) => m.MachinePage),
      },
      {
        path: 'devices/:id',
        title: mark('Appareil - Kiwibi'),
        loadComponent: () => import('./pages/devices/device').then((m) => m.DevicePage),
      },
      {
        path: 'map',
        title: mark('Carte - Kiwibi'),
        loadComponent: () => import('./pages/map/map').then((m) => m.MapPage),
      },
      {
        path: 'places',
        title: mark('Lieux et carte - Kiwibi'),
        loadComponent: () => import('./pages/places/places').then((m) => m.Places),
      },
      {
        path: 'moments',
        title: mark('Revoir un moment - Kiwibi'),
        loadComponent: () => import('./pages/moments/moments').then((m) => m.MomentsPage),
      },
      {
        path: 'modes',
        title: mark('Modes de la maison - Kiwibi'),
        canActivate: [manager],
        loadComponent: () => import('./pages/modes/modes').then((m) => m.ModesPage),
      },
      {
        path: 'alerts',
        title: mark('Alertes - Kiwibi'),
        loadComponent: () => import('./pages/alerts/alerts').then((m) => m.Alerts),
      },
      {
        path: 'integrations',
        title: mark('Intégrations - Kiwibi'),
        canActivate: [manager],
        loadComponent: () => import('./pages/integrations/integrations').then((m) => m.IntegrationsPage),
      },
      {
        path: 'walls',
        title: mark('Écrans muraux - Kiwibi'),
        canActivate: [manager],
        loadComponent: () => import('./pages/walls/walls').then((m) => m.WallsPage),
      },
      {
        path: 'walls/:wall',
        title: mark('Écran mural - Kiwibi'),
        canActivate: [manager],
        canDeactivate: [(page: WallEditor) => page.mayLeave()],
        loadComponent: () => import('./pages/walls/wall-editor').then((m) => m.WallEditor),
      },
      // L'ancienne page « Créer » : une adresse gardée en favori mène là où l'on crée désormais.
      { path: 'create', redirectTo: '/automations' },
      {
        path: 'automations',
        title: mark('Automatismes - Kiwibi'),
        loadComponent: () => import('./pages/automations/automations').then((m) => m.AutomationsPage),
      },
      {
        path: 'questions/:question',
        title: mark('Une question - Kiwibi'),
        loadComponent: () => import('./pages/questions/question').then((m) => m.QuestionPage),
      },
      {
        path: 'automations/:scenario',
        title: mark('Scénario - Kiwibi'),
        canActivate: [manager],
        canDeactivate: [(page: ScenarioEditor) => page.mayLeave()],
        loadComponent: () => import('./pages/automations/scenario-editor').then((m) => m.ScenarioEditor),
      },
      {
        path: 'trash',
        title: mark('Corbeille - Kiwibi'),
        canActivate: [administrator],
        loadComponent: () => import('./pages/trash/trash').then((m) => m.TrashPage),
      },
      {
        path: 'users',
        title: mark('Utilisateurs - Kiwibi'),
        canActivate: [manager],
        loadComponent: () => import('./pages/users/users').then((m) => m.Users),
      },
      {
        path: 'history',
        title: mark('Historique - Kiwibi'),
        canActivate: [manager],
        loadComponent: () => import('./pages/history/history').then((m) => m.HistoryPage),
      },
      {
        path: 'sign-ins',
        title: mark('Connexions - Kiwibi'),
        canActivate: [manager],
        loadComponent: () => import('./pages/sign-ins/sign-ins').then((m) => m.SignIns),
      },
      {
        path: 'readings',
        title: mark('Votre fichier de mesures - Kiwibi'),
        canActivate: [member],
        loadComponent: () => import('./pages/readings/readings').then((m) => m.Readings),
      },
      {
        path: 'account',
        title: mark('Mon compte - Kiwibi'),
        canActivate: [member],
        loadComponent: () => import('./pages/account/account').then((m) => m.Account),
      },
      {
        path: 'support',
        title: mark('Aide et support - Kiwibi'),
        canActivate: [member],
        loadComponent: () => import('./pages/support/support').then((m) => m.SupportPage),
      },
      {
        path: 'support/:id',
        title: mark('Demande d\'aide - Kiwibi'),
        canActivate: [member],
        loadComponent: () => import('./pages/support/thread').then((m) => m.SupportThread),
      },
      { path: '', pathMatch: 'full', redirectTo: 'dashboard' },
    ],
  },
  { path: '**', redirectTo: '' },
];
