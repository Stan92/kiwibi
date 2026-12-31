/** Une station de radio : son nom et l'adresse de son flux. */
export interface Station {
  name: string;
  url: string;
}

/** Une station de l'annuaire. « bitrate » : en kilobits par seconde, 0 s'il n'est pas connu. */
export interface FoundStation extends Station {
  codec: string;
  bitrate: number;
}

/** Ce que les cartes acceptent. */
export const MAX_STATIONS = 12;

/** Une station par ligne, nom et adresse séparés par une tabulation. */
export const encode = (stations: Station[]): string => stations.map((s) => `${s.name}\t${s.url}`).join('\n');

export const decode = (text: string): Station[] =>
  text.split('\n').filter(Boolean).map((line) => {
    const [name, url = ''] = line.split('\t');
    return { name, url };
  });
