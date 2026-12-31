import { Vocabulary } from './catalog';
import { describeOrder, describe as explain } from './events';
import { DeviceEvent } from './models';

const words = new Vocabulary(
  [{ code: 'gas_alarm', kind: 'event', name: 'Alarme de gaz', unit: null, decimals: 0, alert: true }],
  [
    { code: 'reboot', name: 'Redémarrer', warning: null, parameters: [] },
    {
      code: 'tint', name: 'Couleur', warning: null,
      parameters: [{ code: 'value', name: 'Couleur', kind: 'color', required: true, min: null, max: null, unit: null, choices: [] }],
    },
    {
      code: 'switch', name: 'Marche ou arrêt', warning: null,
      parameters: [{
        code: 'state', name: 'État', kind: 'choice', required: true, min: null, max: null, unit: null,
        choices: [{ code: 'on', name: 'Allumer' }, { code: 'off', name: 'Éteindre' }],
      }],
    },
  ],
);
const event = (type: string, data: Record<string, string> = {}, signal: string | null = null) =>
  explain({ id: '', deviceId: '', deviceName: '', placeId: '', type, signal, data, at: '' } as DeviceEvent, words);

describe('événements', () => {
  it('se lisent en clair', () => {
    expect(event('offline')).toMatchObject({ text: 'Hors ligne', alert: true });
    expect(event('commandDone', { command: 'switch', state: 'off' })).toMatchObject({ text: 'Marche ou arrêt : Éteindre', status: 'Fait' });
    expect(event('commandFailed', { command: 'reboot', error: 'occupée' })).toMatchObject({
      text: 'Redémarrer', detail: 'occupée', alert: true, status: 'Refusé',
    });
    expect(event('reported', { score: '66' }, 'gas_alarm').detail).toBe('score 66');
    expect(event('reported', {}, 'gas_alarm')).toMatchObject({ text: 'Alarme de gaz', alert: true });
    expect(event('reported', { score: '66', server_score: '8' }, 'gas_alarm').detail).toBe('carte 66 · serveur 8');
    // Une détection démentie le dit, et n'est plus une alerte.
    expect(event('reported', { score: '66', refuted: 'yes' }, 'gas_alarm')).toMatchObject({ detail: 'score 66 · pas une personne', alert: false });
    // La raison d'un démarrage (SDK 0.9.0) ; une raison inconnue reste dite comme telle.
    expect(event('reported', { reason: 'brownout' }, 'restarted').detail).toBe('tension trop basse');
    expect(event('reported', { reason: 'nouvelle' }, 'restarted').detail).toBe('raison inconnue');
    expect(event('reported', { reason: 'brownout' }, 'motion').detail).toBe('');
  });

  it('mettent une couleur à part, pour la montrer en pastille', () => {
    expect(event('commandDone', { command: 'tint', value: '0a84ff' })).toMatchObject({ text: 'Couleur', color: '0a84ff' });
    expect(event('commandDone', { command: 'switch', state: 'off' }).color).toBeNull();
    const command = { type: 'tint', data: { value: 'ff8800' } } as never;
    expect(describeOrder(command, words)).toEqual({ name: 'Couleur', detail: '', color: 'ff8800' });
  });

  it('disent pourquoi la carte ne pouvait pas se connecter, en revenant', () => {
    expect(event('online').detail).toBe('');
    expect(event('online', { last_error: 'wifi_password', count: '37' }).detail)
      .toBe('Avant de revenir : Mot de passe Wi-Fi refusé (37 fois)');
    expect(event('online', { last_error: 'dns', count: '1' }).detail).toBe('Avant de revenir : Serveur introuvable');
    expect(event('online', { last_error: 'bluetooth' }).detail).toBe('');
  });

  it('gardent leur nom technique s’ils sont inconnus du catalogue', () => {
    expect(event('reported', {}, 'flood').text).toBe('flood');
    expect(event('commandDone', { command: 'siren' }).text).toBe('siren');
    expect(event('offline').status).toBe('');
  });
});
