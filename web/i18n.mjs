// Les traductions (ngx-translate) : `npm run i18n` cherche les textes dans le code de chaque application, en suivant
// ses imports depuis main.ts, les traduit d'après les dictionnaires, et écrit public/i18n/<langue>.json.
// Un texte est repéré sous trois formes, toujours écrit en entier : '…' | translate, t('…'), mark('…').
// La clé est le texte français ; « @nom » est un identifiant, pour un texte qui se traduit autrement (src/i18n/fr).
// Dictionnaires : src/i18n, admin/src/i18n et sandbox/src/i18n (<langue>/*.json), mis en commun.
// Échoue si un texte n'a pas de traduction, si une traduction ne sert plus, ou si une clé est composée (t(`…`)).
// Avec --check (essais GitHub), échoue aussi si un fichier écrit n'est pas celui du dépôt.
import { existsSync, mkdirSync, readFileSync, readdirSync, writeFileSync } from 'node:fs';
import { dirname, join, normalize } from 'node:path';

const check = process.argv.includes('--check');
let failed = false;
const fail = (message) => {
  console.error(message);
  failed = true;
};
const read = (path) => JSON.parse(readFileSync(path, 'utf8'));

/** Tous les dictionnaires d'une langue, mis en commun ; un même texte ne se traduit que d'une façon. */
function dictionary(language) {
  const words = {};
  for (const folder of [`src/i18n/${language}`, `admin/src/i18n/${language}`, `sandbox/src/i18n/${language}`]) {
    if (!existsSync(folder)) continue;
    for (const file of readdirSync(folder).filter((f) => f.endsWith('.json')).sort()) {
      for (const [key, value] of Object.entries(read(`${folder}/${file}`))) {
        if (key in words && words[key] !== value) fail(`${language} : « ${key} » traduit de deux façons (${folder}/${file})`);
        words[key] = value;
      }
    }
  }
  return words;
}

/** Les fichiers d'une application : ceux que main.ts importe, de proche en proche, avec leurs modèles HTML. */
function filesOf(main) {
  const seen = new Set();
  const queue = [normalize(main)];
  while (queue.length) {
    const file = queue.pop();
    if (seen.has(file) || !existsSync(file)) continue;
    seen.add(file);
    if (!file.endsWith('.ts')) continue;
    const text = readFileSync(file, 'utf8');
    for (const [, path] of text.matchAll(/(?:from|import)\s*\(?\s*['"]([^'"]+)['"]/g)) {
      const base = path.startsWith('@kiwibi/') ? join('src/app', path.slice(8)) : path.startsWith('.') ? join(dirname(file), path) : null;
      if (base) queue.push(normalize(`${base}.ts`), normalize(join(base, 'index.ts')));
    }
    for (const [, path] of text.matchAll(/templateUrl:\s*['"]([^'"]+)['"]/g)) queue.push(normalize(join(dirname(file), path)));
  }
  return [...seen].filter((f) => !f.endsWith('.spec.ts'));
}

/** Les clés d'un fichier. Dans un modèle écrit dans un littéral de gabarit, « \\' » vaut « ' ». */
function keysOf(file) {
  // Sans les commentaires, qui donnent des exemples. « by-id/* » ou « image/* » n'en ouvre pas un.
  const text = readFileSync(file, 'utf8').replace(/(?<!\S)\/\*[\s\S]*?\*\//g, '').replace(/^\s*\/\/.*$/gm, '');
  const keys = new Set();
  const unescape = (s) => s.replace(/\\+(['"`\\])/g, '$1');
  const quoted = String.raw`(["'])((?:\\+.|(?!\1)[^\\])*)\1`;
  for (const m of text.matchAll(new RegExp(quoted + String.raw`\s*\|\s*translate\b`, 'g'))) keys.add(unescape(m[2]));
  for (const m of text.matchAll(new RegExp(String.raw`(?<![\w.$])(?:t|mark)\(\s*` + quoted, 'g'))) keys.add(unescape(m[2]));
  for (const m of text.matchAll(/(?<![\w.$])(?:t|mark)\(\s*`/g)) fail(`${file} : clé composée t(\`…\`) : écrire t('… {{nom}} …', { nom })`);
  // « (a ? 'x' : 'y') | translate » : seule la dernière clé serait vue ; chacune doit avoir son tuyau.
  if (/:\s*(["'])[^"'\n]*\1\s*\)\s*\|\s*translate\b/.test(text)) fail(`${file} : choix de clé avant le tuyau : écrire a ? ('x' | translate) : ('y' | translate)`);
  return keys;
}

const english = dictionary('en');
const french = dictionary('fr');
const used = new Set();
const apps = [
  { name: 'Kiwibi', main: 'src/main.ts', output: 'public/i18n' },
  { name: 'administration', main: 'admin/src/main.ts', output: 'admin/public/i18n' },
  { name: 'bac à sable', main: 'sandbox/src/main.ts', output: 'sandbox/public/i18n' },
];
for (const app of apps) {
  const files = filesOf(app.main);
  const keys = new Set(files.flatMap((file) => [...keysOf(file)]));
  const outputs = { en: {}, fr: {} };
  for (const key of [...keys].sort()) {
    used.add(key);
    if (key in english) outputs.en[key] = english[key];
    else fail(`${app.name} : pas de traduction anglaise pour « ${key} »`);
    if (key.startsWith('@')) {
      if (key in french) outputs.fr[key] = french[key];
      else fail(`${app.name} : pas de texte français pour l'identifiant « ${key} »`);
    }
  }
  for (const [language, words] of Object.entries(outputs)) {
    const path = `${app.output}/${language}.json`;
    const text = JSON.stringify(words, null, 2) + '\n';
    if (check) {
      if (!existsSync(path) || readFileSync(path, 'utf8').replace(/\r\n/g, '\n') !== text) fail(`${path} n'est pas à jour : lancer npm run i18n`);
    } else {
      mkdirSync(app.output, { recursive: true });
      writeFileSync(path, text);
    }
  }
}
for (const [language, words] of [['en', english], ['fr', french]])
  for (const key of Object.keys(words)) if (!used.has(key)) fail(`${language} : traduction qui ne sert plus : « ${key} »`);
process.exit(failed ? 1 : 0);
