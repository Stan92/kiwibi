import { signInLanguage } from './language';
import { language } from './locale';
import { HttpClient, HttpErrorResponse } from '@angular/common/http';
import { Injectable, computed, inject, signal } from '@angular/core';
import { Router } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import { Profile, SignIn } from './models';

/**
 * L'utilisateur connecté. Le jeton d'accès reste en mémoire ; celui de renouvellement est dans un cookie que
 * les scripts ne peuvent pas lire. Recharger la page redemande donc un jeton au serveur.
 */
@Injectable({ providedIn: 'root' })
export class Session {
  private readonly http = inject(HttpClient);
  private readonly router = inject(Router);

  private access: { token: string; expiresAt: number } | null = null;
  private renewing: Promise<string | null> | null = null;

  private readonly current = signal<Profile | null>(null);
  readonly profile = this.current.asReadonly();
  readonly signedIn = computed(() => this.current() !== null);
  /** Peut modifier les appareils et les utilisateurs de ses lieux. Le serveur le vérifie aussi. */
  readonly canManage = computed(() => this.signedIn() && this.current()?.role !== 'user');
  /** Peut créer et supprimer des lieux. */
  readonly isSuper = computed(() => this.current()?.role === 'superAdministrator');
  /** Un collaborateur de Kiwibi en assistance ; null pour un membre du compte. */
  readonly assistance = computed(() => this.current()?.assistance ?? null);
  /**
   * Un membre du compte, pas un collaborateur en assistance : lui seul gère les utilisateurs, son compte, les clés
   * des cartes, les suppressions et ses favoris.
   */
  readonly member = computed(() => this.signedIn() && !this.assistance());
  /**
   * Un espace du bac à sable : rien n'en sort (e-mails, notifications, webhooks, invitations), pas d'IA. Le serveur
   * refuse aussi ; les pages ne proposent pas ce qu'il refuserait.
   */
  readonly sandbox = computed(() => this.current()?.kind === 'sandbox');
  /** Le compte des démonstrations, remis à zéro chaque nuit. */
  readonly demo = computed(() => this.current()?.kind === 'demo');

  private readonly onWall = signal(false);
  /** Ce navigateur est la tablette d'un écran mural : sa session n'ouvre que la page « /wall ». */
  readonly wall = this.onWall.asReadonly();
  private readonly onPass = signal(false);
  /** Ce navigateur est celui d'un invité de passage : sa session n'ouvre que la page « /pass ». */
  readonly pass = this.onPass.asReadonly();

  /** Au démarrage de la page : retrouve la session du navigateur, s'il y en a une. */
  async restore(): Promise<void> {
    try {
      if (await this.renew()) await this.loadProfile();
    } catch (error) {
      // Une tablette d'écran mural ou le téléphone d'un invité : le serveur refuse son profil, avec un type qui le dit.
      const type = error instanceof HttpErrorResponse && error.status === 403 ? error.error?.type : null;
      if (type === 'urn:kiwibi:wall') this.onWall.set(true);
      else if (type === 'urn:kiwibi:pass') this.onPass.set(true);
      else this.clear(); // serveur arrêté : la page de connexion le dira
    }
  }

  /** Rend vrai si un second code est demandé. */
  async login(email: string, password: string): Promise<boolean> {
    return this.enter('/api/auth/login', { email, password });
  }

  /** Une clé d'accès : la réponse de l'appareil, et l'état reçu avec les options. Pas de second code. */
  async loginWithPasskey(credential: object, state: string): Promise<void> {
    await this.enter('/api/auth/passkey', { credential, state });
  }

  async confirmTwoFactor(code: string): Promise<void> {
    await this.enter('/api/auth/two-factor', { code });
  }

  /**
   * Rend vrai si l'adresse est à confirmer par le lien envoyé : personne n'est connecté d'ici là. Sans envoi
   * d'e-mails, l'installation connecte aussitôt.
   */
  async register(request: {
    displayName: string; accountName: string; email: string; password: string; form: string | null; website: string;
    /** Le lien d'une invitation de l'équipe Kiwibi : il impose et confirme l'adresse. */
    invitation?: string;
  }): Promise<boolean> {
    const answer = await firstValueFrom(this.http.post<SignIn & { addressToConfirm?: boolean }>('/api/auth/register', request));
    if (answer.addressToConfirm) return true;
    this.keep(answer);
    await this.loadProfile();
    return false;
  }

  /** Le lien de l'e-mail d'inscription : l'adresse est confirmée, et la personne connectée. */
  async confirmSignUp(token: string): Promise<void> {
    await this.enter('/api/auth/register/confirm', { token });
  }

  /** Arrivée d'un collaborateur depuis l'administration, avec le code de son ticket. */
  async enterAssistance(code: string): Promise<void> {
    await this.enter('/api/auth/assistance', { code });
  }

  /** Arrivée du visiteur d'un espace d'essai, par le bouton « Ouvrir Kiwibi » du bac à sable. */
  async enterSandbox(code: string): Promise<void> {
    await this.enter('/api/auth/sandbox', { code });
  }

  /**
   * Une tablette arrive avec le code d'un écran mural : elle reçoit la session de l'écran, sans profil (l'écran n'est
   * pas une personne, « /api/me » lui est refusé). Seule la page « /wall » s'en sert.
   */
  async enterWall(code: string): Promise<void> {
    this.keep(await firstValueFrom(this.http.post<SignIn>('/api/auth/wall', { code })));
    this.current.set(null);
    this.onWall.set(true);
  }

  /** Un invité touche « Ouvrir » : il reçoit la session de son accès de passage, sans profil. Page « /pass » seulement. */
  async enterPass(code: string): Promise<void> {
    this.keep(await firstValueFrom(this.http.post<SignIn>('/api/auth/pass', { code })));
    this.current.set(null);
    this.onWall.set(false);
    this.onPass.set(true);
  }

  async acceptInvitation(token: string, password: string): Promise<void> {
    await this.enter('/api/auth/invitation/accept', { token, password });
  }

  /** Relit le profil, après l'avoir modifié. */
  reload(): Promise<void> {
    return this.loadProfile();
  }

  /** Le serveur a déjà fermé la session : il reste à l'oublier ici. */
  forget(): void {
    this.clear();
  }

  async logout(): Promise<void> {
    await firstValueFrom(this.http.post('/api/auth/logout', null));
    this.clear();
    await this.router.navigateByUrl('/login');
  }

  /** Un jeton encore valable, renouvelé au besoin. Null : il faut se reconnecter. */
  async token(): Promise<string | null> {
    return this.access && this.access.expiresAt - Date.now() > 30_000 ? this.access.token : this.renew();
  }

  /** Plusieurs demandes au même moment partagent un seul renouvellement. */
  renew(): Promise<string | null> {
    return (this.renewing ??= this.askToken().finally(() => (this.renewing = null)));
  }

  /** La session est finie : retour à la connexion, puis à la page où l'on était. */
  async expire(): Promise<void> {
    if (!this.signedIn()) return;
    this.clear();
    await this.router.navigate(['/login'], { queryParams: { returnUrl: this.router.url } });
  }

  private async askToken(): Promise<string | null> {
    try {
      return this.keep(await firstValueFrom(this.http.post<SignIn>('/api/auth/refresh', null)));
    } catch (error) {
      if (error instanceof HttpErrorResponse && error.status === 401) return (this.access = null);
      throw error;
    }
  }

  private async enter(url: string, body: object): Promise<boolean> {
    const answer = await firstValueFrom(this.http.post<SignIn>(url, body));
    if (answer.twoFactorRequired) return true;
    this.keep(answer);
    await this.loadProfile();
    return false;
  }

  private keep(answer: SignIn): string {
    this.access = { token: answer.accessToken!, expiresAt: Date.parse(answer.expiresAt!) };
    return this.access.token;
  }

  private async loadProfile(): Promise<void> {
    const me = await firstValueFrom(this.http.get<Profile>('/api/me'));
    this.current.set(me);
    this.onWall.set(false);
    this.onPass.set(false);
    // Choisie juste avant de se connecter, la langue devient celle du compte ; sinon celle du compte s'impose (signInLanguage).
    const keep = signInLanguage(me.language, language());
    if (keep) void firstValueFrom(this.http.put('/api/me/language', { language: keep })).catch(() => undefined);
  }

  private clear(): void {
    this.access = null;
    this.current.set(null);
    this.onWall.set(false);
    this.onPass.set(false);
  }
}
