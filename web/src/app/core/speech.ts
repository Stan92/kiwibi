import { mark, t } from './translation';
/** La reconnaissance vocale du navigateur. TypeScript ne la décrit pas : elle n'existe pas partout. */
export interface Recognizer {
  lang: string;
  interimResults: boolean;
  onresult: ((event: { results: ArrayLike<ArrayLike<{ transcript: string }>> }) => void) | null;
  onerror: ((event: { error: string }) => void) | null;
  onend: (() => void) | null;
  start(): void;
  stop(): void;
  abort(): void;
}

/** Null si ce navigateur ne sait pas écouter. */
export function newRecognizer(): Recognizer | null {
  const host = window as { SpeechRecognition?: new () => Recognizer; webkitSpeechRecognition?: new () => Recognizer };
  const kind = host.SpeechRecognition ?? host.webkitSpeechRecognition;
  return kind ? new kind() : null;
}

const reasons: Record<string, string> = {
  'not-allowed': mark('Le micro est refusé à Kiwibi. Autorisez-le dans les réglages du navigateur, ou écrivez.'),
  'service-not-allowed': mark('La dictée est désactivée sur cet appareil. Activez-la dans ses réglages, ou écrivez.'),
  'audio-capture': mark('Aucun micro n\'a été trouvé.'),
  'no-speech': mark('Rien n\'a été entendu. Réessayez.'),
  network: mark('La dictée a besoin d’une connexion à Internet.'),
};
export const speechProblem = (error: string): string => t(reasons[error] ?? mark('La dictée n\'a pas marché. Réessayez, ou écrivez.'));
