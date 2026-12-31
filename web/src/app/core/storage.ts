/** Un choix gardé dans ce navigateur. S'il l'interdit, le choix vaut jusqu'à la fermeture de la page. */
export function readChoice(name: string): string | null {
  try {
    return localStorage.getItem(`kiwibi.${name}`);
  } catch {
    return null;
  }
}

export function forgetChoice(name: string): void {
  try {
    localStorage.removeItem(`kiwibi.${name}`);
  } catch {
    // rien à faire
  }
}

export function saveChoice(name: string, value: string): void {
  try {
    localStorage.setItem(`kiwibi.${name}`, value);
  } catch {
    // rien à faire
  }
}
