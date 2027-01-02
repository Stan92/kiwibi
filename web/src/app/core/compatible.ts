import { guideCards } from './guides';
import { mark } from './translation';

/** Est-ce que ça marche avec Kiwibi ? « computer » : oui, avec un petit ordinateur entre les deux. */
export type Answer = 'tried' | 'should' | 'computer' | 'no';
/** Par où un appareil entre dans Kiwibi. */
export type Entry = 'none' | 'card' | 'plug' | 'sensor' | 'zigbee' | 'machine' | 'camera';

/** Un appareil du catalogue. */
export interface Compatible {
  id: string;
  name: string;
  model: string;
  /** Une phrase de la bibliothèque d'où il vient, presque toujours en anglais. */
  about: string | null;
  kind: string;
  icon: string;
  color: string;
  answer: Answer;
  entry: Entry;
  does: string[];
  why: string;
  /** S'il ne marche pas : d'autres, qui marchent. Seulement sur sa fiche. */
  instead: Compatible[];
}

/** Ce que la personne lit sur la boîte d'un appareil que le catalogue ne connaît pas. */
export type Spoken = 'sensor' | 'machine' | 'zigbee';

export const answers: Record<Answer, { icon: string; name: string; tone: string }> = {
  tried: { icon: 'bi-patch-check', name: mark('Essayé'), tone: 'tried' },
  should: { icon: 'bi-check-circle', name: mark('Devrait marcher'), tone: 'should' },
  computer: { icon: 'bi-pc-display-horizontal', name: mark('Avec un petit ordinateur'), tone: 'computer' },
  no: { icon: 'bi-x-circle', name: mark('Ne marche pas'), tone: 'no' },
};

const computer = mark('Un petit ordinateur toujours allumé, comme un Raspberry Pi');

/** Ce qu'il faut avoir en plus de l'appareil. */
export const needs: Partial<Record<Entry, string[]>> = {
  zigbee: [computer, mark('Une antenne Zigbee USB')],
  machine: [computer, mark('Un adaptateur USB vers RS485, ou un câble réseau si la machine a une prise réseau')],
  camera: [computer],
};

/** Le guide qui l'installe : il porte le nom de l'entrée. */
export const guideOf = (entry: Entry) => guideCards.find((card) => card.code === entry);
