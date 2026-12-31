import { delayText } from './alerts';
import { dateFormat } from './locale';
import { runText } from './scenario-runs';
import { Names, ScenarioRun, ScenarioStep } from './scenarios';
import { t } from './translation';

/** Une question d'un scénario, posée à la personne connectée. */
export interface Question {
  id: string;
  scenarioId: string;
  scenario: string;
  place: string;
  text: string;
  at: string;
  expiresAt: string;
  state: 'open' | 'yes' | 'no' | 'expired' | 'stopped';
  /** Qui a répondu. */
  by: string | null;
  /** Ce qui partira si la réponse est Oui. */
  next: ScenarioStep[];
  run: ScenarioRun;
}

const hour = dateFormat({ timeStyle: 'short' });

/** « Maison, 18:12 · encore 13 minutes ». */
export function askedText({ place, at, expiresAt }: Question, now: number): string {
  const minutes = Math.ceil((Date.parse(expiresAt) - now) / 60_000);
  const asked = { place, time: hour().format(new Date(at)) };
  return minutes > 0 ? t('{{place}}, {{time}} · encore {{delay}}', { ...asked, delay: delayText(minutes) }) : t('{{place}}, {{time}}', asked);
}

/** Une question close : ce qui a été répondu, et ce que cela a donné. */
export function closedText({ state, by, run }: Question, names: Names): { title: string; detail: string; icon: string } {
  const nothing = t("Rien n'a été fait.");
  const name = by ?? t('Une personne partie');
  switch (state) {
    case 'no': return { title: t('{{name}} a répondu Non', { name }), detail: nothing, icon: 'bi-x-circle' };
    case 'expired': return { title: t("Personne n'a répondu à temps"), detail: nothing, icon: 'bi-hourglass-bottom' };
    case 'stopped': return { title: t('Le scénario a été arrêté avant la réponse'), detail: nothing, icon: 'bi-stop-circle' };
    default: {
      const title = t('{{name}} a répondu Oui', { name });
      if (run.result === 'done') return { title, detail: t("C'est fait."), icon: 'bi-check-circle' };
      if (run.result === 'sent') return { title, detail: t("C'est parti."), icon: 'bi-send' };
      // Kiwibi n'a pas encore repris la main : quelques secondes.
      if (run.result === 'waiting' && run.steps.at(-1)?.ask) return { title, detail: t('Un instant…'), icon: 'bi-hourglass-split' };
      const told = runText(run, names);
      return { title, detail: run.result === 'stopped' ? `${nothing} ${told.charAt(0).toUpperCase()}${told.slice(1)}.` : `${told.charAt(0).toUpperCase()}${told.slice(1)}.`, icon: run.result === 'waiting' ? 'bi-hourglass-split' : 'bi-exclamation-circle' };
    }
  }
}
