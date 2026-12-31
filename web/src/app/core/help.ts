import { mark, t } from './translation';
import { PageError } from './errors';

export type HelpSubject = 'connection' | 'alerts' | 'account' | 'other';
export type HelpState = 'waiting' | 'answered' | 'closed';

export interface HelpRow {
  id: string;
  subject: HelpSubject;
  deviceName: string | null;
  state: HelpState;
  createdAt: string;
  lastAt: string;
  excerpt: string;
}

export interface HelpMessage {
  id: string;
  at: string;
  fromSupport: boolean;
  authorName: string;
  text: string;
  image: boolean;
}

export interface HelpDeviceContext {
  id: string;
  model: string | null;
  category: string | null;
  version: string | null;
  sdk: string | null;
  online: boolean;
  lastSeenAt: string | null;
  cause: string | null;
  cardError: string | null;
  cardErrorCount: number | null;
  wifi: number | null;
}

/** Ce qui part avec la demande, montré au client avant l'envoi. */
export interface HelpContext {
  app: string;
  browser: string | null;
  language: string;
  page: string | null;
  role: string;
  device: HelpDeviceContext | null;
}

export interface HelpThread {
  id: string;
  subject: HelpSubject;
  deviceId: string | null;
  deviceName: string | null;
  state: HelpState;
  createdAt: string;
  closedAt: string | null;
  context: HelpContext;
  messages: HelpMessage[];
}

/** Des clés : traduites à l'affichage. */
export const helpSubjects: Record<HelpSubject, string> = {
  connection: mark('Une carte ne se connecte pas'),
  alerts: mark('Une alerte ou un e-mail'),
  account: mark('Mon compte'),
  other: mark('Autre chose'),
};

export const helpStates: Record<HelpState, { name: string; tone: string }> = {
  waiting: { name: mark('En attente de réponse'), tone: 'text-bg-warning' },
  answered: { name: mark('Répondu'), tone: 'text-bg-success' },
  closed: { name: mark('Fermée'), tone: 'text-bg-secondary' },
};

export const helpMaxText = 2000;
const maxSide = 1600;
const maxBytes = 1024 * 1024;

/**
 * Une capture d'écran réduite et réécrite en JPEG, en base64 pour l'envoi : elle perd ce que le téléphone y avait
 * noté. Refusée si elle reste trop lourde.
 */
export async function toScreenshot(file: Blob): Promise<string> {
  const image = await createImageBitmap(file).catch(() => null);
  const canvas = document.createElement('canvas');
  const pen = canvas.getContext('2d');
  if (!image || !pen) throw new PageError(t('Cette image ne peut pas être lue. Essayez un fichier JPEG ou PNG.'));
  const scale = Math.min(1, maxSide / Math.max(image.width, image.height));
  canvas.width = Math.round(image.width * scale);
  canvas.height = Math.round(image.height * scale);
  pen.fillStyle = 'white';
  pen.fillRect(0, 0, canvas.width, canvas.height);
  pen.drawImage(image, 0, 0, canvas.width, canvas.height);
  image.close();
  const blob = await new Promise<Blob | null>((resolve) => canvas.toBlob(resolve, 'image/jpeg', 0.8));
  if (!blob) throw new PageError(t('L\'image n\'a pas pu être préparée.'));
  if (blob.size > maxBytes) throw new PageError(t('Cette image est trop lourde, même réduite.'));
  const bytes = new Uint8Array(await blob.arrayBuffer());
  let text = '';
  for (let i = 0; i < bytes.length; i += 0x8000) text += String.fromCharCode(...bytes.subarray(i, i + 0x8000));
  return btoa(text);
}

/** Le modèle, la version et le SDK connus d'un appareil, en une ligne ; vide si rien n'est connu. */
export function deviceSummary(d: HelpDeviceContext): string {
  return [d.model, d.category, d.version, d.sdk ? `SDK ${d.sdk}` : null].filter(Boolean).join(' · ');
}
