// Au-delà, le QR code deviendrait trop dense pour l'appareil photo d'un téléphone.
const longest = 1200;

/**
 * L'adresse que porte le QR code d'une nouvelle carte : la page « /connect » de Kiwibi, avec le code de connexion
 * après « # ». Le navigateur n'envoie jamais cette partie au serveur : la clé ne passe par aucun journal.
 * Null si le code est trop long pour un QR code lisible.
 */
export function connectLink(origin: string, code: string): string | null {
  const link = `${origin}/connect#${encodeURIComponent(code)}`;
  return link.length > longest ? null : link;
}

/** Le code de connexion reçu par cette adresse, ou null si ce n'en est pas un. */
export const connectCode = (fragment: string | null): string | null => (fragment?.startsWith('mqtts://') ? fragment : null);
