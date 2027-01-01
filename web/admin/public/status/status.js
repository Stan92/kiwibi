// La page d'état publique. Sans bibliothèque : elle doit s'ouvrir vite sur un téléphone qui capte mal.
(() => {
  'use strict';
  const texts = {
    fr: {
      title: 'État de Kiwibi', services: 'Les services', past: "Ce qui s'est passé depuis 30 jours",
      note: "Si tout va bien ici mais qu'un appareil reste hors ligne, le souci est sans doute chez vous : vérifiez son alimentation et votre Wi-Fi.",
      description: "Kiwibi fonctionne-t-il en ce moment ? L'état de chaque service, et les 90 derniers jours.",
      sum: {
        good: 'Tous les services fonctionnent', disturbed: 'Un service est perturbé', down: 'Un service est en panne',
        maintenance: 'Maintenance en cours', incident: 'Incident en cours', unknown: 'Vérification en cours…', lost: "L'état de Kiwibi ne se lit pas",
      },
      lost: 'Vérifiez votre connexion. Si elle marche, le serveur de Kiwibi est sans doute arrêté.',
      level: { good: 'Opérationnel', maintenance: 'En maintenance', disturbed: 'Perturbé', down: 'En panne', unknown: 'Pas vérifié' },
      service: {
        site: ['Site et application', 'Ouvrir Kiwibi, voir ses mesures, envoyer une commande'],
        cards: ['Liaison des appareils', 'Les cartes envoient leurs mesures et reçoivent les commandes'],
        mails: ['E-mails', 'Alertes, invitations et mots de passe oubliés'],
      },
      state: { current: 'En cours', coming: 'À venir', ended: 'Terminé' },
      kind: { maintenance: 'Maintenance', incident: 'Incident' },
      from: (a, b) => `Du ${a} au ${b}`, checked: (when) => `Vérifié à ${when}`, up: (n) => `${n} %`, nothing: "Aucun incident n'a été annoncé.",
      ago: ['il y a 90 jours', 'il y a 30 jours'], today: "aujourd'hui", history: (up) => `${up} de disponibilité sur 90 jours`,
    },
    en: {
      title: 'Kiwibi status', services: 'Services', past: 'What happened in the last 30 days',
      note: 'If everything is fine here but a device stays offline, the problem is probably on your side: check its power supply and your Wi-Fi.',
      description: 'Is Kiwibi working right now? The status of each service, and the last 90 days.',
      sum: {
        good: 'All services are working', disturbed: 'A service is degraded', down: 'A service is down',
        maintenance: 'Maintenance in progress', incident: 'Incident in progress', unknown: 'Checking…', lost: 'The status of Kiwibi cannot be read',
      },
      lost: 'Check your connection. If it works, the Kiwibi server is probably down.',
      level: { good: 'Operational', maintenance: 'Under maintenance', disturbed: 'Degraded', down: 'Down', unknown: 'Not checked' },
      service: {
        site: ['Website and app', 'Open Kiwibi, see your readings, send a command'],
        cards: ['Device connection', 'Boards send their readings and receive commands'],
        mails: ['Emails', 'Alerts, invitations and forgotten passwords'],
      },
      state: { current: 'In progress', coming: 'Coming up', ended: 'Over' },
      kind: { maintenance: 'Maintenance', incident: 'Incident' },
      from: (a, b) => `From ${a} to ${b}`, checked: (when) => `Checked at ${when}`, up: (n) => `${n}%`, nothing: 'No incident was announced.',
      ago: ['90 days ago', '30 days ago'], today: 'today', history: (up) => `${up} uptime over 90 days`,
    },
  };
  const byId = (id) => document.getElementById(id);

  /** La langue choisie ici, sinon celle du navigateur. Gardée dans ce navigateur, sans cookie. */
  const stored = () => { try { return localStorage.getItem('kiwibi-status-language'); } catch { return null; } };
  let language = texts[stored()] ? stored() : (navigator.language || 'fr').toLowerCase().startsWith('fr') ? 'fr' : 'en';
  let state = null, lost = false;

  /** Un élément et ce qu'il contient. Les textes reçus ne sont jamais lus comme du HTML. */
  function make(tag, className, ...content) {
    const element = document.createElement(tag);
    if (className) element.className = className;
    element.append(...content.filter((c) => c !== null));
    return element;
  }
  function icon(level) {
    const svg = document.createElementNS('http://www.w3.org/2000/svg', 'svg');
    svg.setAttribute('class', `icon ${level}`);
    svg.setAttribute('aria-hidden', 'true');
    const use = document.createElementNS('http://www.w3.org/2000/svg', 'use');
    use.setAttribute('href', `#${level}`);
    svg.append(use);
    return svg;
  }

  const locale = () => (language === 'fr' ? 'fr-FR' : 'en-US');
  const moment = (iso) => new Date(iso).toLocaleString(locale(), { day: 'numeric', month: 'long', hour: '2-digit', minute: '2-digit' });
  const day = (iso) => new Date(iso).toLocaleDateString(locale(), { day: 'numeric', month: 'long', timeZone: 'UTC' });
  const percent = (n) => texts[language].up(new Intl.NumberFormat(locale(), { maximumFractionDigits: 2 }).format(n));

  function notice(n) {
    const t = texts[language];
    const level = n.kind === 'maintenance' ? 'maintenance' : n.state === 'current' ? 'down' : 'unknown';
    return make('article', `notice ${n.state} ${n.kind}`, icon(level),
      make('div', '', make('h3', '', `${t.kind[n.kind]} · ${t.state[n.state]}`), make('p', '', n.text),
        make('p', 'small', t.from(moment(n.startsAt), moment(n.endsAt)))));
  }

  function service(s) {
    const t = texts[language];
    const [name, what] = t.service[s.service];
    const told = make('p', 'small told', '\u00a0');
    const bars = make('div', 'bars');
    bars.setAttribute('role', 'img');
    bars.setAttribute('aria-label', s.uptime === null ? t.level.unknown : t.history(percent(s.uptime)));
    for (const d of s.days) {
      const bar = make('span', d.level ?? 'unknown');
      const text = `${day(d.day)} · ${t.level[d.level ?? 'unknown']}${d.uptime === null ? '' : ` · ${percent(d.uptime)}`}`;
      bar.title = text;
      const tell = () => { told.textContent = text; };
      bar.addEventListener('pointerenter', tell);
      bar.addEventListener('click', tell);
      bars.append(bar);
    }
    return make('article', 'service',
      make('div', 'line', make('div', '', make('h3', '', name), make('p', 'small', what)),
        make('p', `state ${s.level}`, icon(s.level), t.level[s.level])),
      bars,
      make('div', 'line small scale', make('span', 'large', t.ago[0]), make('span', 'narrow', t.ago[1]), make('span', 'uptime', s.uptime === null ? '' : t.history(percent(s.uptime))), make('span', '', t.today)),
      told);
  }

  function show() {
    const t = texts[language];
    document.documentElement.lang = language;
    document.title = t.title;
    document.querySelector('meta[name=description]').content = t.description;
    for (const element of document.querySelectorAll('[data-text]')) if (t[element.dataset.text]) element.textContent = t[element.dataset.text];
    for (const button of document.querySelectorAll('[data-language]')) button.setAttribute('aria-pressed', String(button.dataset.language === language));

    const notices = state?.notices ?? [];
    const now = notices.filter((n) => n.state === 'current');
    let level = lost || !state ? 'unknown' : !state.services.length ? 'unknown' : state.level;
    let title = lost ? t.sum.lost : t.sum[level];
    // Tout répond, mais l'équipe a annoncé quelque chose : c'est elle qui sait.
    if (level === 'good' && now.length) {
      const incident = now.some((n) => n.kind === 'incident');
      level = incident ? 'disturbed' : 'maintenance';
      title = incident ? t.sum.incident : t.sum.maintenance;
    }
    const sum = byId('sum');
    sum.className = `card sum ${level}`;
    sum.replaceChildren(icon(level), make('div', '', make('p', 'big', title),
      lost ? make('p', '', t.lost) : null,
      state?.at ? make('p', 'small', t.checked(new Date(state.at).toLocaleTimeString(locale(), { hour: '2-digit', minute: '2-digit' }))) : null));

    const shown = notices.filter((n) => n.state !== 'ended');
    byId('current').hidden = !shown.length;
    byId('current').replaceChildren(...shown.map(notice));
    byId('services').hidden = !state?.services.length;
    byId('rows').replaceChildren(...(state?.services ?? []).map(service));
    const ended = notices.filter((n) => n.state === 'ended');
    byId('past').hidden = !state;
    byId('ended').replaceChildren(...(ended.length ? ended.map(notice) : [make('p', 'none', t.nothing)]));
  }

  async function read() {
    try {
      const answer = await fetch('now', { signal: AbortSignal.timeout(15000) });
      if (!answer.ok) throw new Error(String(answer.status));
      state = await answer.json();
      lost = false;
    } catch {
      lost = true;
    }
    show();
  }

  for (const button of document.querySelectorAll('[data-language]')) {
    button.addEventListener('click', () => {
      language = button.dataset.language;
      try { localStorage.setItem('kiwibi-status-language', language); } catch { /* navigation privée */ }
      show();
    });
  }
  show();
  void read();
  setInterval(() => { if (!document.hidden) void read(); }, 60000);
  document.addEventListener('visibilitychange', () => { if (!document.hidden) void read(); });
})();
