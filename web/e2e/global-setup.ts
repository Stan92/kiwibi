import { spawnSync } from 'node:child_process';
import { existsSync, readFileSync } from 'node:fs';
import { homedir } from 'node:os';
import { join } from 'node:path';

/**
 * Avant les parcours : retire de Mosquitto les accès des cartes créées par les séries précédentes (racine
 * « kiwibi-e2e »), qui sinon s'accumulent et ralentissent la connexion des nouvelles ; met au repos, dans la base, les
 * règles et les automatismes de leurs comptes. Les mots de passe viennent de l'environnement (essais GitHub) ou des
 * secrets utilisateur de Kiwibi.Cloud, comme pour le serveur lui-même.
 */
export default function clearLastRun() {
  const secrets = process.platform === 'win32'
    ? join(process.env['APPDATA'] ?? '', 'Microsoft', 'UserSecrets', 'kiwibi-cloud', 'secrets.json')
    : join(homedir(), '.microsoft', 'usersecrets', 'kiwibi-cloud', 'secrets.json');
  const kept = existsSync(secrets) ? JSON.parse(readFileSync(secrets, 'utf-8').replace(/^\uFEFF/, '')) : {};
  const clear = (variable: string, ...command: string[]) => {
    const password = process.env[variable] ?? kept[variable.replaceAll('__', ':')];
    if (!password) return;
    const run = spawnSync('dotnet', ['../tools/Kiwibi.Simulator/bin/Debug/net10.0/Kiwibi.Simulator.dll', ...command], {
      env: { ...process.env, [variable]: password }, encoding: 'utf-8',
    });
    if (run.status !== 0) throw new Error(`Ménage des essais impossible : ${run.stderr || run.stdout}`);
  };
  clear('Kiwibi__Mqtt__Password', '--clear', 'kiwibi-e2e');
  clear('Kiwibi__DatabasePassword', '--rest', 'kiwibi_e2e');
}
