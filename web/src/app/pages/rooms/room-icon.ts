import { fold } from '../../shared/search/search';

/** Les mêmes mots, dans le même ordre, que le serveur (RoomIcons.cs) : l'icône montrée est celle qu'il gardera. Un essai du serveur compare les deux. */
const guesses: [icon: string, words: string[]][] = [
  ["bathroom", ["salle de bain", "salle d'eau", "douche", "bathroom", "shower"]],
  ["toilet", ["toilette", "wc", "toilet", "restroom"]],
  ["kitchen", ["cuisine", "kitchen"]],
  ["dining", ["salle a manger", "dining"]],
  ["kids", ["enfant", "bebe", "jeux", "kid", "nursery", "baby", "playroom"]],
  ["living", ["salon", "sejour", "living", "lounge", "family room"]],
  ["bedroom", ["chambre", "bedroom", "dortoir"]],
  ["office", ["bureau", "atelier", "office", "study", "workshop"]],
  ["garage", ["garage", "parking", "carport"]],
  ["laundry", ["buanderie", "lingerie", "laundry"]],
  ["basement", ["cave", "sous-sol", "cellier", "basement", "cellar", "pantry"]],
  ["attic", ["grenier", "combles", "attic", "loft"]],
  ["garden", ["jardin", "serre", "potager", "garden", "greenhouse", "yard"]],
  ["terrace", ["terrasse", "balcon", "veranda", "terrace", "balcony", "patio", "porch"]],
  ["entrance", ["entree", "couloir", "hall", "palier", "escalier", "entrance", "entry", "hallway", "corridor", "stairs"]],
];

/** « Chambre d'enfant » contient le mot « enfant ». */
const spaced = (text: string): string => text.replace(/[-'’]/g, ' ');

/** L'icône qui va avec ce nom : une clé de « roomIcons ». */
export function iconFor(name: string): string {
  const text = ' ' + spaced(fold(name));
  return guesses.find(([, words]) => words.some((word) => text.includes(' ' + spaced(word))))?.[0] ?? 'other';
}
