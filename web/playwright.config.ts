import { defineConfig, devices } from '@playwright/test';
import { resolve } from 'node:path';

/**
 * Les essais de bout en bout : un vrai navigateur, le vrai serveur, les vrais PostgreSQL et Mosquitto. Comme en
 * production, Kiwibi sert lui-même le front compilé. La base et les adresses MQTT sont à part.
 */
const port = 5141;
const aiPort = 5142;
const adminPort = 5144;
export const adminUrl = `http://localhost:${adminPort}`;
const sandboxPort = 5145;
/** Les capteurs du commerce et Zigbee2MQTT, avec leur propre rôle de base : même mot de passe que pour les essais du serveur. */
export const intakePort = 5146;
/** Et par le web, où nginx lui passerait les demandes. */
export const intakeWebPort = 5148;
const intakeRolePassword = 'Role-porte-3-essais';
const intakeFiles = resolve('node_modules/.cache/kiwibi-intake');
/** Le rôle de la base réservé à l'administration : même mot de passe que pour les essais du serveur. */
const adminRolePassword = 'Role-admin-2-essais';
/** Kiwibi lui-même, pour créer des comptes clients depuis les parcours de l'administration. */
export const kiwibiUrl = `http://localhost:${port}`;
const e2eDatabase = 'Host=127.0.0.1;Port=5430;Database=kiwibi_e2e';
/** Le bac à sable : son rôle de base, et le secret qu'il partage avec Kiwibi (adresse interne, clés des cartes). */
const sandboxRolePassword = 'Role-bac-a-sable-2-essais';
const sandboxSecret = 'secret-commun-du-bac-a-sable-pour-les-parcours';
export const sandboxUrl = `http://localhost:${sandboxPort}`;
const sandboxSettings = {
  urls: sandboxUrl,
  webroot: resolve('dist/kiwibi-sandbox/browser'),
  'ConnectionStrings:Sandbox': `${e2eDatabase};Username=kiwibi_sandbox`,
  'Kiwibi:SandboxDatabasePassword': sandboxRolePassword,
  'Kiwibi:PublicUrl': sandboxUrl,
  'Kiwibi:Sandbox:Secret': sandboxSecret,
  'Kiwibi:Sandbox:KiwibiUrl': `http://127.0.0.1:${port}`,
  'Kiwibi:Sandbox:AppUrl': kiwibiUrl,
  // Les cartes virtuelles se relient au Mosquitto des essais, sous la racine des parcours.
  'Kiwibi:Sandbox:Broker:Host': '127.0.0.1',
  'Kiwibi:Sandbox:Broker:Port': '1885',
  'Kiwibi:Sandbox:Broker:Tls': 'false',
  'Kiwibi:Sandbox:Broker:Root': 'kiwibi-e2e',
  'Kiwibi:Sandbox:IntervalSeconds': '5',
  // Sans e-mails, le lien d'entrée est rendu à la page, qui le suit.
  'Smtp:Serveur': '',
  'Kiwibi:Monitoring:LokiUrl': '',
  'Kiwibi:Monitoring:PrometheusUrl': '',
  'Kiwibi:Security:EntryRequestsPerMinute': '100000',
};
const intakeSettings = {
  'ConnectionStrings:Intake': `${e2eDatabase};Username=kiwibi_intake`,
  'Kiwibi:IntakeDatabasePassword': intakeRolePassword,
  'Kiwibi:Intake:Port': intakePort,
  'Kiwibi:Intake:HttpPort': intakeWebPort,
  'Kiwibi:Intake:Certificate': `${intakeFiles}/fullchain.pem`,
  'Kiwibi:Intake:Key': `${intakeFiles}/privkey.pem`,
};
/** L'administration, avec son propre rôle de base. Aussi pour la commande « lien » (e2e/admin.ts). */
export const adminSettings = {
  urls: `http://localhost:${adminPort}`,
  webroot: resolve('dist/kiwibi-admin/browser'),
  'ConnectionStrings:Admin': `${e2eDatabase};Username=kiwibi_admin`,
  'Kiwibi:AdminDatabasePassword': adminRolePassword,
  'Kiwibi:PublicUrl': `http://localhost:${adminPort}`,
  // Où un collaborateur entre avec l'accès d'assistance d'un client.
  'Kiwibi:Admin:AppUrl': kiwibiUrl,
  // Le registre public n'est jamais interrogé pendant les parcours.
  'Kiwibi:Admin:ZigbeeLibraryUrl': '',
  'Smtp:Serveur': '',
  'Kiwibi:Monitoring:LokiUrl': '',
  'Kiwibi:Monitoring:PrometheusUrl': '',
  'Kiwibi:Security:EntryRequestsPerMinute': '100000',
  'Kiwibi:Map:TileUrl': '/favicon.svg',
  // Les mêmes faux services d'IA que Kiwibi.
  'Kiwibi:Ai:OpenAiUrl': `http://127.0.0.1:${aiPort}`,
  'Kiwibi:Ai:AnthropicUrl': `http://127.0.0.1:${aiPort}`,
};
const settings = {
  urls: kiwibiUrl,
  // L'IA d'un compte peut être sur ce PC : le faux service.
  'Kiwibi:Ai:PrivateAddresses': 'true',
  webroot: resolve('dist/kiwibi-web/browser'),
  'ConnectionStrings:Kiwibi': `${e2eDatabase};Username=kiwibi`,
  // Kiwibi donne ce mot de passe au rôle de l'administration, qui démarre après lui.
  'Kiwibi:AdminDatabasePassword': adminRolePassword,
  // De même pour le rôle du bac à sable, et son adresse interne.
  'Kiwibi:SandboxDatabasePassword': sandboxRolePassword,
  'Kiwibi:IntakeDatabasePassword': intakeRolePassword,
  'Kiwibi:Sandbox:Secret': sandboxSecret,
  'Kiwibi:Sandbox:Url': sandboxUrl,
  'ConnectionStrings:Redis': '127.0.0.1:6381,defaultDatabase=2',
  'Kiwibi:OpenRegistration': 'true',
  // Là où une application extérieure peut demander un accès.
  'Kiwibi:PublicUrl': `http://localhost:${port}`,
  'Kiwibi:StatusUrl': `http://localhost:${adminPort}/status/`,
  'Kiwibi:Mqtt:Port': '1885',
  // Une adresse pour les cartes, sinon aucun code de connexion n'est proposé. Le boîtier de e2e/machines.spec.ts s'y connecte.
  'Kiwibi:Mqtt:DeviceUrl': 'mqtts://127.0.0.1:8885',
  'Kiwibi:Mqtt:DeviceCertificate': '../../docker/mosquitto/certificates/ca.crt',
  'Kiwibi:Mqtt:Root': 'kiwibi-e2e',
  // Les capteurs du commerce sont proposés. Seul le faux Zigbee2MQTT (e2e/zigbee.spec.ts) se connecte, sur ce PC.
  'Kiwibi:Intake:Host': 'capteurs.example',
  'Kiwibi:Intake:Url': 'https://capteurs.example',
  // Rien ne sort de ce PC : ni e-mail, ni journal, ni recherche d'adresse, ni fond de carte.
  'Smtp:Serveur': '',
  'Kiwibi:Monitoring:LokiUrl': '',
  'Kiwibi:Monitoring:PrometheusUrl': '',
  'Kiwibi:Geocoding:Url': '',
  'Kiwibi:Radio:DirectoryUrl': '',
  'Kiwibi:Machines:ModelsUrl': `http://127.0.0.1:${aiPort}/mbmap`,
  'Kiwibi:Weather:Url': '',
  // Le direct est proposé, mais personne ne répond ici : e2e/live.spec.ts joue la caméra.
  'Kiwibi:Live:VideoUrl': 'http://127.0.0.1:9',
  'Kiwibi:Unusual:Shown': 'true',
  'Kiwibi:Map:TileUrl': '/favicon.svg',
  // De faux services d'IA (e2e/ai-services.mjs) : aucune clé, même inventée, ne part chez les vrais.
  'Kiwibi:Ai:OpenAiUrl': `http://127.0.0.1:${aiPort}`,
  'Kiwibi:Ai:AnthropicUrl': `http://127.0.0.1:${aiPort}`,
  // Tous les essais créent leur compte depuis ce même PC.
  'Kiwibi:Security:EntryRequestsPerMinute': '100000',
  'Kiwibi:Security:SignUpsPerHour': '100000',
  // Un robot remplit le formulaire plus vite qu'une personne : ici, c'en est un.
  'Kiwibi:Security:SignUpMinimumSeconds': '0',
};

export default defineConfig({
  testDir: 'e2e',
  // Accès à Mosquitto laissés par les séries précédentes : retirés avant de commencer.
  globalSetup: './e2e/global-setup.ts',
  fullyParallel: true,
  forbidOnly: !!process.env['CI'],
  // Sans le programme de fond : chaque essai doit lire la page que le serveur vient de donner, pas une copie gardée.
  use: {
    baseURL: settings.urls, locale: 'fr-FR', timezoneId: 'Europe/Paris', trace: 'retain-on-failure', serviceWorkers: 'block',
    // « Se connecter plus vite ? » est déjà proposé : seul e2e/passkeys.spec.ts le voit.
    storageState: { cookies: [], origins: [{ origin: settings.urls, localStorage: [{ name: 'kiwibi.passkey-offered', value: '1' }] }] },
  },
  projects: [
    { name: 'ordinateur', use: { ...devices['Desktop Chrome'] } },
    { name: 'mobile', use: { ...devices['Pixel 7'] } },
  ],
  webServer: [{
    command: `node e2e/ai-services.mjs ${aiPort}`,
    url: `http://127.0.0.1:${aiPort}/`,
    reuseExistingServer: false,
  }, {
    command: `dotnet bin/Debug/net10.0/Kiwibi.Cloud.dll ${Object.entries(settings).map(([name, value]) => `"--${name}=${value}"`).join(' ')}`,
    cwd: '../src/Kiwibi.Cloud',
    env: { ASPNETCORE_ENVIRONMENT: 'Development' },
    url: `${settings.urls}/api/health`,
    reuseExistingServer: false,
  }, {
    command: `dotnet bin/Debug/net10.0/Kiwibi.Admin.dll ${Object.entries(adminSettings).map(([name, value]) => `"--${name}=${value}"`).join(' ')}`,
    cwd: '../src/Kiwibi.Admin',
    env: { ASPNETCORE_ENVIRONMENT: 'Development' },
    url: `${adminSettings.urls}/api/health`,
    reuseExistingServer: false,
  }, {
    command: `dotnet bin/Debug/net10.0/Kiwibi.Sandbox.dll ${Object.entries(sandboxSettings).map(([name, value]) => `"--${name}=${value}"`).join(' ')}`,
    cwd: '../src/Kiwibi.Sandbox',
    env: { ASPNETCORE_ENVIRONMENT: 'Development' },
    url: `${sandboxUrl}/api/health`,
    reuseExistingServer: false,
  }, {
    command: `dotnet ../../tools/Kiwibi.Simulator/bin/Debug/net10.0/Kiwibi.Simulator.dll --certificate "${intakeFiles}" && dotnet bin/Debug/net10.0/Kiwibi.Intake.dll ${Object.entries(intakeSettings).map(([name, value]) => `"--${name}=${value}"`).join(' ')}`,
    cwd: '../src/Kiwibi.Intake',
    port: intakePort,
    reuseExistingServer: false,
  }],
});
