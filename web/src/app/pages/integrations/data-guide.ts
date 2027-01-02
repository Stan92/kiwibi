import { Component, computed, signal } from '@angular/core';
import { TranslatePipe } from '@ngx-translate/core';
import { language } from '../../core/locale';
import { t } from '../../core/translation';
import { CopyField } from '../../shared/copy-field';
import { Pick } from '../../shared/pick';

type Tool = 'excel' | 'powerbi' | 'program';
type Kind = 'measures' | 'faults' | 'devices';

/** L'adresse à donner à un tableur : en français, il ne comprend que les nombres à virgule. */
export const sheetAddress = (origin: string, kind: Kind, comma: boolean): string =>
  `${origin}/api/data/v1/${kind}?${kind === 'devices' ? '' : 'days=30&'}format=csv${comma ? '&decimal=comma' : ''}`;

/** La marche à suivre pour lire ses mesures depuis un tableur ou un programme, pas à pas. */
@Component({
  selector: 'kiwibi-data-guide',
  imports: [CopyField, Pick, TranslatePipe],
  template: `
    <div class="mb-3"><kiwibi-pick [label]="'Votre outil' | translate" [choices]="tools()" [(value)]="tool" /></div>
    <div class="mb-3"><kiwibi-pick [label]="'Ce que vous voulez lire' | translate" [choices]="kinds()" [(value)]="kind" /></div>
    @if (tool() === 'program') {
      <kiwibi-copy fieldId="data-command" [label]="'Une commande pour essayer' | translate" [value]="command()" [lines]="3" [wrap]="true" />
      <p class="form-text">{{ "La clé se met dans l'en-tête « Authorization », jamais dans l'adresse. La réponse est en JSON ; ajoutez « format=csv » pour un tableau." | translate }}</p>
    } @else {
      <kiwibi-copy fieldId="data-address" [label]="'Adresse à coller' | translate" [value]="address()" />
      <ol class="mt-3 mb-2 ps-3">
        @if (tool() === 'excel') {
          <li>{{ "Dans Excel, onglet « Données », cliquez sur « À partir du web », puis collez l'adresse." | translate }}</li>
        } @else {
          <li>{{ "Dans Power BI Desktop, cliquez sur « Obtenir les données », puis « Web », et collez l'adresse." | translate }}</li>
        }
        <li>{{ "Dans la fenêtre qui s'ouvre, choisissez « De base » à gauche, et non « Anonyme »." | translate }}</li>
        <li>{{ "Nom d'utilisateur : kiwibi. Mot de passe : la clé de cet accès." | translate }}</li>
        <li>{{ 'Cliquez sur « Se connecter », puis sur « Charger ».' | translate }}</li>
      </ol>
      <p class="form-text mb-2">{{ 'Pour remettre les chiffres à jour : « Actualiser ». La clé est gardée sur cet ordinateur, pas dans le fichier.' | translate }}</p>
    }
    @if (kind() === 'measures') {
      <p class="form-text mb-0">{{ "L'adresse lit les 30 derniers jours, une ligne par heure. Changez « days=30 » (366 au plus) ou ajoutez « &detail=day » pour une ligne par jour." | translate }}</p>
    } @else if (kind() === 'faults') {
      <p class="form-text mb-0">{{ "L'adresse lit les 30 derniers jours. Changez « days=30 » (366 au plus)." | translate }}</p>
    }
  `,
})
export class DataGuide {
  protected readonly tool = signal<Tool | null>('excel');
  protected readonly kind = signal<Kind | null>('measures');

  protected readonly tools = computed(() => [
    { key: 'excel' as const, name: 'Excel' }, { key: 'powerbi' as const, name: 'Power BI' }, { key: 'program' as const, name: t('Un programme') },
  ]);
  protected readonly kinds = computed(() => [
    { key: 'measures' as const, name: t('Mesures') }, { key: 'faults' as const, name: t('Pannes') }, { key: 'devices' as const, name: t('Appareils') },
  ]);
  protected readonly address = computed(() => sheetAddress(location.origin, this.kind() ?? 'measures', language() === 'fr'));
  protected readonly command = computed(() => {
    const kind = this.kind() ?? 'measures';
    return `curl -H "Authorization: Bearer ${t('VOTRE_CLÉ')}" "${location.origin}/api/data/v1/${kind}${kind === 'devices' ? '' : '?days=30'}"`;
  });
}
