import { spawnSync } from 'node:child_process';
import { existsSync, readFileSync } from 'node:fs';
import { homedir } from 'node:os';
import { join } from 'node:path';

/**
 * Avant les parcours : retire de Mosquitto les accès des cartes créées par les séries précédentes (racine
 * « kiwibi-e2e »), qui sinon s'accumulent et ralentissent la connexion des nouvelles. Le mot de passe du serveur vient
 * de l'environnement (essais GitHub) ou des secrets utilisateur de Kiwibi.Cloud, comme pour le serveur lui-même.
 */
export default function clearTestRoot() {
  const secrets = process.platform === 'win32'
    ? join(process.env['APPDATA'] ?? '', 'Microsoft', 'UserSecrets', 'kiwibi-cloud', 'secrets.json')
    : join(homedir(), '.microsoft', 'usersecrets', 'kiwibi-cloud', 'secrets.json');
  const password = process.env['Kiwibi__Mqtt__Password']
    ?? (existsSync(secrets) ? JSON.parse(readFileSync(secrets, 'utf-8').replace(/^\uFEFF/, ''))['Kiwibi:Mqtt:Password'] : undefined);
  if (!password) return;
  const run = spawnSync('dotnet', ['../tools/Kiwibi.Simulator/bin/Debug/net10.0/Kiwibi.Simulator.dll', '--clear', 'kiwibi-e2e'], {
    env: { ...process.env, Kiwibi__Mqtt__Password: password }, encoding: 'utf-8',
  });
  if (run.status !== 0) throw new Error(`Ménage de Mosquitto impossible : ${run.stderr || run.stdout}`);
}
