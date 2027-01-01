import { t } from './translation';

/** Ce que Kiwibi peut dire de la fin d'une batterie. */
export interface BatteryOutlook {
  /** « learning » : aucune décharge complète encore vue ; « steady » : le niveau ne baisse pas vraiment. */
  outlook: 'learning' | 'steady' | 'draining';
  /** Dans combien d'heures elle sera vide, si l'appareil reste allumé. */
  hours: number | null;
  /** La fin de la décharge complète qui sert de modèle. */
  learnedAt: string | null;
  /** Le niveau prévu d'ici là. */
  ahead: { at: string; level: number }[];
}

/** « environ 5 heures ». Jamais plus précis : c'est une estimation. */
export function leftText(hours: number): string {
  if (hours < 0.75) return t("moins d'une heure");
  if (hours < 1.5) return t('environ 1 heure');
  if (hours < 36) return t('environ {{count}} heures', { count: Math.round(hours) });
  const days = Math.round(hours / 24);
  return days < 60 ? t('environ {{count}} jours', { count: days }) : t('plus de 2 mois');
}

/** La phrase principale de la prévision, et ce qui l'explique. */
export function outlookText(battery: BatteryOutlook, day: (date: string) => string): { title: string; detail: string } {
  if (battery.outlook === 'learning') {
    return { title: t('Pas encore de prévision'), detail: t("Kiwibi attend d'avoir vu cette batterie se vider une fois entièrement, jusqu'à 5 %.") };
  }
  if (battery.outlook === 'steady') {
    return { title: t('Pas de prévision en ce moment'), detail: t('Le niveau ne baisse pas assez pour en dire la fin.') };
  }
  if (!battery.hours) return { title: t('Batterie presque vide'), detail: t("L'appareil peut s'éteindre d'un moment à l'autre.") };
  return {
    title: t('Vide dans {{left}}', { left: leftText(battery.hours) }),
    detail: t("D'après sa dernière décharge complète, le {{day}}. Une estimation : elle change avec l'usage.", { day: day(battery.learnedAt!) }),
  };
}
