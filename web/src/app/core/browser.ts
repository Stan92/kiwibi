import { t } from './translation';
// L'ordre compte : Edge, Opera et Samsung Internet se disent aussi Chrome, et Chrome se dit aussi Safari.
const browsers: [RegExp, string][] = [
  [/Edg(e|A|iOS)?\//, 'Edge'], [/OPR\//, 'Opera'], [/SamsungBrowser\//, 'Samsung Internet'],
  [/Firefox\/|FxiOS\//, 'Firefox'], [/Chrome\/|CriOS\//, 'Chrome'], [/Safari\//, 'Safari'],
];
const systems: [RegExp, string, string][] = [
  [/iPhone/, 'iPhone', 'bi-phone'], [/iPad/, 'iPad', 'bi-tablet'], [/Android/, 'Android', 'bi-phone'],
  [/Windows/, 'Windows', 'bi-laptop'], [/Macintosh/, 'Mac', 'bi-laptop'], [/Linux|X11/, 'Linux', 'bi-laptop'],
];

/** « Chrome sur Windows », d'après ce que le navigateur dit de lui-même. */
export function describeBrowser(agent: string | null): { name: string; icon: string } {
  const text = agent ?? '';
  const browser = browsers.find(([pattern]) => pattern.test(text))?.[1] ?? t('Navigateur inconnu');
  const system = systems.find(([pattern]) => pattern.test(text));
  return { name: system ? t('{{browser}} sur {{system}}', { browser, system: system[1] }) : browser, icon: system?.[2] ?? 'bi-globe' };
}
