import { Recipe } from '../../core/recipes';
import { mark } from '../../core/translation';

/** Où se range ce que l'on crée, et ce que l'on en dit. */
export const homes: Record<Recipe['makes'], { link: string; params?: { tab: string }; name: string; said: string }> = {
  rule: { link: '/alerts', name: mark('Alertes'), said: mark("C'est actif, dans vos alertes.") },
  scenario: {
    link: '/automations', params: { tab: 'scenarios' }, name: mark('Automatismes, onglet « Scénarios »'), said: mark("C'est actif, dans vos automatismes."),
  },
  schedule: {
    link: '/automations', params: { tab: 'schedules' }, name: mark('Automatismes, onglet « Commandes programmées »'), said: mark("C'est actif, dans vos automatismes."),
  },
};
