/** Un trait : le numéro de sa couleur, et ses points dans un carré gradué de 0 à 255. */
export interface Stroke {
  ink: number;
  points: [number, number][];
}

// Ce que les cartes acceptent.
export const MAX_STROKES = 80;
export const MAX_POINTS = 600;
/** Plus près du point précédent, un point n'est pas gardé : un trait lent épuiserait le dessin. */
const MIN_DISTANCE = 4;

const hex = (value: number) => value.toString(16).padStart(2, '0');

/** « 10a0b2040.3ffff » : les traits séparés par un point, chacun avec sa couleur puis x et y en hexadécimal. */
export const encode = (strokes: Stroke[]): string =>
  strokes.map((s) => s.ink + s.points.map(([x, y]) => hex(x) + hex(y)).join('')).join('.');

export const decode = (text: string): Stroke[] =>
  text.split('.').filter(Boolean).map((stroke) => ({
    ink: +stroke[0],
    points: (stroke.slice(1).match(/.{4}/g) ?? []).map((p) => [parseInt(p.slice(0, 2), 16), parseInt(p.slice(2), 16)]),
  }));

export const isFull = (strokes: Stroke[]): boolean =>
  strokes.length >= MAX_STROKES || strokes.reduce((sum, s) => sum + s.points.length, 0) >= MAX_POINTS;

/** Prolonge le dernier trait. Rend la même liste si le point est trop proche, ou le dessin plein. */
export function extend(strokes: Stroke[], point: [number, number]): Stroke[] {
  const last = strokes.at(-1);
  if (!last || strokes.reduce((sum, s) => sum + s.points.length, 0) >= MAX_POINTS) return strokes;
  const [x, y] = last.points.at(-1)!;
  if (Math.hypot(point[0] - x, point[1] - y) < MIN_DISTANCE) return strokes;
  return [...strokes.slice(0, -1), { ...last, points: [...last.points, point] }];
}
