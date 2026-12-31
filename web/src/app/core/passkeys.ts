import { PageError } from './errors';
import { t } from './translation';

/** Ce que le serveur donne pour lancer un échange : les options pour le navigateur, et l'état à lui rendre. */
export interface PasskeyChallenge {
  options: object;
  state: string;
}

/** Une clé d'accès de la personne, telle que « Mon compte » la montre. */
export interface Passkey {
  id: string;
  name: string;
  createdAt: string;
  lastUsedAt: string | null;
}

/** Ce navigateur sait-il créer et utiliser des clés d'accès (et lire les options en JSON) ? */
export function passkeysSupported(): boolean {
  return typeof PublicKeyCredential !== 'undefined'
    && typeof PublicKeyCredential.parseCreationOptionsFromJSON === 'function'
    && typeof PublicKeyCredential.parseRequestOptionsFromJSON === 'function';
}

/**
 * Crée une clé sur cet appareil (Face ID, empreinte, code, Windows Hello). À appeler juste après un geste de la
 * personne : Safari refuse sinon.
 */
export async function createPasskey(options: object): Promise<object> {
  try {
    const publicKey = PublicKeyCredential.parseCreationOptionsFromJSON(options as PublicKeyCredentialCreationOptionsJSON);
    const credential = await navigator.credentials.create({ publicKey });
    return (credential as PublicKeyCredential).toJSON();
  } catch (error) {
    throw refusal(error, t("Une clé d'accès pour ce compte existe déjà sur cet appareil."));
  }
}

/**
 * Demande une clé à l'appareil. Avec `stop`, la demande est « discrète » : le navigateur propose ses
 * clés dans le champ e-mail, et rien ne s'affiche s'il n'en a pas. Rend null si elle est arrêtée.
 */
export async function usePasskey(options: object, stop?: AbortSignal): Promise<object | null> {
  try {
    const publicKey = PublicKeyCredential.parseRequestOptionsFromJSON(options as PublicKeyCredentialRequestOptionsJSON);
    const credential = await navigator.credentials.get(stop ? { publicKey, mediation: 'conditional', signal: stop } : { publicKey });
    return credential ? (credential as PublicKeyCredential).toJSON() : null;
  } catch (error) {
    if (stop?.aborted) return null;
    throw refusal(error, t("Aucune clé d'accès de cet appareil n'est connue de Kiwibi."));
  }
}

/** La demande discrète est-elle possible ici ? */
export async function conditionalPasskeys(): Promise<boolean> {
  return passkeysSupported() && (await PublicKeyCredential.isConditionalMediationAvailable?.()) === true;
}

const offered = 'kiwibi.passkey-offered';

/**
 * Proposer une clé après une connexion par mot de passe ? Une seule fois par appareil, sur un téléphone ou une
 * tablette qui a Face ID, une empreinte ou un code, et à quelqu'un qui n'a encore aucune clé.
 */
export async function shouldOfferPasskey(hasPasskeys: () => Promise<boolean>): Promise<boolean> {
  if (!passkeysSupported() || localStorage.getItem(offered) || !matchMedia('(pointer: coarse)').matches) return false;
  if (!(await PublicKeyCredential.isUserVerifyingPlatformAuthenticatorAvailable())) return false;
  if (await hasPasskeys()) return false;
  localStorage.setItem(offered, '1');
  return true;
}

/** Un nom proposé pour la clé créée sur cet appareil : « iPhone », « Mac », « Windows »… modifiable ensuite. */
export function deviceName(agent = navigator.userAgent): string {
  const systems: [RegExp, string][] = [
    [/iPhone/, 'iPhone'], [/iPad/, 'iPad'], [/Android/, 'Android'], [/Macintosh|Mac OS X/, 'Mac'],
    [/Windows/, 'Windows'], [/CrOS/, 'Chromebook'], [/Linux/, 'Linux'],
  ];
  return systems.find(([pattern]) => pattern.test(agent))?.[1] ?? t('Cet appareil');
}

function refusal(error: unknown, invalidState: string): PageError {
  const name = error instanceof DOMException ? error.name : '';
  return new PageError(
    name === 'InvalidStateError' ? invalidState
    : name === 'NotAllowedError' || name === 'AbortError' ? t("C'est annulé : l'appareil n'a pas confirmé. Recommencez quand vous voulez.")
    : t("Cet appareil n'a pas pu utiliser de clé d'accès."),
  );
}

/**
 * La connexion par clé d'une page d'entrée, dans Kiwibi comme dans l'administration : la proposition discrète du
 * navigateur dans le champ e-mail, et le bouton. Les options sont préparées d'avance, car Safari veut que la demande à
 * l'appareil suive aussitôt le geste.
 */
export class PasskeyEntry {
  readonly supported = passkeysSupported();
  private quiet?: AbortController;
  private ready?: Promise<PasskeyChallenge>;

  /**
   * @param ask demande les options au serveur (« /api/auth/passkey/options »).
   * @param signIn envoie la réponse de l'appareil, puis entre.
   * @param run montre l'attente et l'erreur éventuelle, comme les autres gestes de la page.
   */
  constructor(
    private readonly ask: () => Promise<PasskeyChallenge>,
    private readonly signIn: (credential: object, state: string) => Promise<void>,
    private readonly run: (action: () => Promise<void>) => Promise<void>,
  ) {}

  start(): void {
    if (!this.supported) return;
    this.ready = this.prepare();
    void this.offerQuietly();
  }

  stop(): void {
    this.quiet?.abort();
  }

  /** Le bouton « Se connecter avec une clé d'accès ». */
  use(): Promise<void> {
    this.stop();
    return this.run(async () => {
      const challenge = await (this.ready ?? this.prepare());
      this.ready = this.prepare();   // un échange ne sert qu'une fois
      const credential = await usePasskey(challenge.options);
      if (credential) await this.signIn(credential, challenge.state);
    });
  }

  /** Le navigateur propose les clés qu'il a pour ce site ; rien s'il n'en a pas. */
  private async offerQuietly(): Promise<void> {
    if (!(await conditionalPasskeys())) return;
    this.quiet = new AbortController();
    try {
      const challenge = await this.prepare();
      const credential = await usePasskey(challenge.options, this.quiet.signal);
      if (credential) await this.run(() => this.signIn(credential, challenge.state));
    } catch {
      // Une demande discrète qui échoue ne dérange personne : le bouton et le mot de passe restent là.
    }
  }

  private prepare(): Promise<PasskeyChallenge> {
    const asked = this.ask();
    asked.catch(() => undefined);   // préparé d'avance : l'erreur ne compte que si le bouton s'en sert
    return asked;
  }
}
