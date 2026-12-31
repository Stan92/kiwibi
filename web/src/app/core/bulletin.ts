/** Le bulletin par e-mail de la personne connectée. */
export interface Bulletin {
  rhythm: 'never' | 'daily' | 'weekly';
  /** De 1 (lundi) à 7 (dimanche), pour celui de la semaine. */
  day: number;
  /** « 08:00 » */
  time: string;
  /** Null : aucun n'est prévu. */
  nextAt: string | null;
}
