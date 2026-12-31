export interface Point {
  at: string;
  average: number;
  min: number;
  max: number;
}

/** Entre quelles valeurs une mesure se tient d'ordinaire à cette heure (UTC). */
export interface UsualRange {
  hour: number;
  low: number;
  high: number;
}

export interface BandPoint {
  time: number;
  low: number;
  high: number;
}

const MINUTE = 60_000;
const HOUR = 60 * MINUTE;

/**
 * La zone habituelle entre deux instants : chaque heure donne ses valeurs à son milieu, reliées entre elles. Coupée là
 * où une heure manque.
 */
export function usualBand(ranges: UsualRange[], from: number, to: number): BandPoint[][] {
  const known = new Map(ranges.map((r) => [r.hour, r]));
  const parts: BandPoint[][] = [];
  let part: BandPoint[] = [];
  const cut = () => {
    if (part.length > 1) parts.push(part);
    part = [];
  };
  const between = (a: BandPoint, b: BandPoint, time: number): BandPoint => {
    const share = (time - a.time) / (b.time - a.time);
    return { time, low: a.low + share * (b.low - a.low), high: a.high + share * (b.high - a.high) };
  };
  let before: BandPoint | null = null;
  // Une heure de plus de chaque côté : la zone va jusqu'aux deux bords.
  for (let time = Math.floor(from / HOUR) * HOUR - HOUR / 2; time <= to + HOUR; time += HOUR) {
    const range = known.get(new Date(time).getUTCHours());
    const point = range ? { time, low: range.low, high: range.high } : null;
    if (!point) cut();
    else if (before) {
      const [a, b] = [Math.max(from, before.time), Math.min(to, time)];
      if (a < b) {
        if (!part.length) part.push(between(before, point, a));
        part.push(between(before, point, b));
      }
    }
    before = point;
  }
  cut();
  return parts;
}

/** Des graduations rondes (1, 2 ou 5 fois une puissance de 10), environ « count », qui entourent les valeurs. */
export function valueTicks(min: number, max: number, count: number): number[] {
  // Une valeur qui ne bouge pas reste au milieu, au lieu d'occuper toute la hauteur.
  if (max - min < 1e-9) [min, max] = [min - 1, max + 1];
  const raw = (max - min) / count;
  const power = 10 ** Math.floor(Math.log10(raw));
  const step = power * ([1, 2, 5].find((n) => n * power >= raw) ?? 10);
  const first = Math.floor(min / step);
  const last = Math.ceil(max / step);
  // Arrondi : sinon 3 × 0,1 donnerait 0,30000000000000004.
  return Array.from({ length: last - first + 1 }, (_, i) => Number(((first + i) * step).toPrecision(12)));
}

/** Des heures ou des jours ronds, à l'heure locale, au plus « count ». */
export function timeTicks(from: number, to: number, count: number): number[] {
  const steps = [5, 10, 15, 30, 60, 120, 180, 360, 720, 1440, 2880, 7200, 10_080, 20_160];
  const minutes = steps.find((s) => (to - from) / (s * MINUTE) <= count) ?? steps.at(-1)!;
  const ticks: number[] = [];
  const date = new Date(from);
  date.setHours(0, 0, 0, 0);
  while (date.getTime() <= to) {
    if (date.getTime() >= from) ticks.push(date.getTime());
    // Par le calendrier local : minuit reste minuit, même quand on change d'heure.
    if (minutes >= 1440) date.setDate(date.getDate() + minutes / 1440);
    else date.setMinutes(date.getMinutes() + minutes);
  }
  return ticks;
}

/** Coupe la courbe là où des mesures manquent : la relier inventerait des valeurs. */
export function segments(points: Point[]): Point[][] {
  if (!points.length) return [];
  const times = points.map((p) => Date.parse(p.at));
  const gaps = times.slice(1).map((t, i) => t - times[i]);
  // L'écart habituel : certaines cartes mesurent toutes les cinq secondes, d'autres toutes les heures.
  const usual = [...gaps].sort((a, b) => a - b)[Math.floor(gaps.length / 2)] ?? 0;
  const parts: Point[][] = [[points[0]]];
  points.slice(1).forEach((point, i) => {
    if (gaps[i] > usual * 3) parts.push([]);
    parts.at(-1)!.push(point);
  });
  return parts;
}
