import { Order, Values, Vocabulary, canPrepare, startValues, withChoices } from './catalog';
import { DeviceElement, allName, allows, elementKey, everyElement, label, lightCodes, orderCode, split } from './elements';
import { t } from './translation';

/** Ce qui peut recevoir une commande préparée d'avance : un appareil, ou un élément qu'il porte (une ampoule). */
export interface Target {
  /** Null : l'appareil lui-même. « * » : tous ses éléments d'une même sorte. */
  element: string | null;
  /** La sorte de l'élément : elle distingue « toutes les ampoules » de « tous les volets » d'une même carte. */
  kind?: string;
  name: string;
  /** Avec leur code complet : « light.on » pour une ampoule. */
  orders: Order[];
}

interface Card {
  name: string;
  capabilities: string[];
  state: Values;
  elements: DeviceElement[];
}

/** Même règle que le serveur : renommer un élément, ou le retirer, se fait devant l'écran. */
const canPlan = (order: Order): boolean =>
  canPrepare(order) && !order.manual && ![lightCodes.name, lightCodes.remove].includes(split(order.code)?.code ?? '');

/** « Allumée : oui ou non » décrit un état. Pour une commande, on choisit un geste : allumer, ou éteindre. */
export function asAction(order: Order): Order {
  const [only, ...others] = order.parameters;
  if (split(order.code)?.code !== lightCodes.on || only?.kind !== 'switch' || others.length) return order;
  const choices = [{ code: 'on', name: t('Allumer') }, { code: 'off', name: t('Éteindre') }];
  return { ...order, name: t('Allumer ou éteindre'), parameters: [{ ...only, name: t('Action'), kind: 'choice', choices }] };
}

/** Les éléments d'abord : c'est eux que l'on cherche, plus que la carte qui les porte. Ce qui n'a rien à recevoir est omis. */
export function targetsOf(card: Card, words: Vocabulary): Target[] {
  const elements = card.elements.flatMap((element): Target[] => {
    const kind = words.kind(element.kind);
    return kind ? [{
      element: element.id, kind: element.kind, name: label(element, kind.name),
      orders: kind.orders.filter((o) => allows(element, o.code)).map((o) => ({ ...o, code: orderCode(kind.kind, o.code) })),
    }] : [];
  });
  // D'un coup, dès qu'il y en a deux : ce qu'au moins un comprend.
  const together = [...new Set(card.elements.map((e) => e.kind))].flatMap((code): Target[] => {
    const [kind, those] = [words.kind(code), elements.filter((e) => e.kind === code)];
    const orders = those.flatMap((e) => e.orders);
    return kind && those.length > 1
      ? [{ element: everyElement, kind: code, name: allName(kind), orders: orders.filter((o, i) => orders.findIndex((other) => other.code === o.code) === i) }] : [];
  });
  const own: Target = { element: null, name: card.name, orders: card.capabilities.flatMap((code) => words.order(code) ?? []) };
  return [...together, ...elements, own].map((target) => ({ ...target, orders: target.orders.filter(canPlan).map(asAction) })).filter((target) => target.orders.length);
}

/** La cible d'une commande déjà choisie. */
export function targetFor(targets: Target[], type: string, data: Values): Target | undefined {
  const [element, kind] = [data[elementKey] ?? null, split(type)?.kind];
  return targets.find((one) => one.element === element && (element !== everyElement || !kind || one.kind === kind));
}

/** L'ordre à remplir, avec les choix propres à la carte. Null s'il n'existe pas pour cette cible. */
export function orderOf(target: Target | undefined, type: string, state: Values): Order | null {
  const order = target?.orders.find((o) => o.code === type);
  return order ? withChoices(order, state) : null;
}

/** Les valeurs de départ d'une commande : celles en vigueur, et l'élément qu'elle vise. */
export function valuesFor(target: Target, order: Order, card: Pick<Card, 'state' | 'elements'>): Values {
  if (target.element === null) return startValues(order, card.state);
  // Un élément range ses réglages sous le code court : « on », pas « light.on ».
  const state = card.elements.find((e) => e.id === target.element)?.state ?? {};
  return { ...startValues({ ...order, code: split(order.code)!.code }, state), [elementKey]: target.element };
}
