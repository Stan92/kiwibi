import { PageError } from './errors';
import { t } from './translation';

const size = 256;

/** Le plus grand carré au centre d'une image. */
export function centerSquare(width: number, height: number): { x: number; y: number; side: number } {
  const side = Math.min(width, height);
  return { x: (width - side) / 2, y: (height - side) / 2, side };
}

/**
 * L'image choisie, recadrée en carré, réduite et réécrite en JPEG. Elle perd ainsi ce que le téléphone y avait noté,
 * comme l'endroit où elle a été prise.
 */
export function toAvatar(file: Blob): Promise<Blob> {
  return redraw(file, 'image/jpeg', (image, canvas) => {
    canvas.width = canvas.height = size;
    const { x, y, side } = centerSquare(image.width, image.height);
    return [x, y, side, side];
  });
}

/** Le logo entier, réduit s'il est grand, avec sa transparence. */
export function toLogo(file: Blob): Promise<Blob> {
  return redraw(file, 'image/png', (image, canvas) => {
    const scale = Math.min(1, 480 / image.width, 240 / image.height);
    canvas.width = Math.max(1, Math.round(image.width * scale));
    canvas.height = Math.max(1, Math.round(image.height * scale));
    return [0, 0, image.width, image.height];
  });
}

/** @param frame donne sa taille au dessin, et rend la partie de l'image à garder. */
async function redraw(
  file: Blob, type: 'image/jpeg' | 'image/png', frame: (image: ImageBitmap, canvas: HTMLCanvasElement) => [number, number, number, number],
): Promise<Blob> {
  const image = await createImageBitmap(file).catch(() => null);
  const canvas = document.createElement('canvas');
  const pen = canvas.getContext('2d');
  if (!image || !pen) throw new PageError(t('Cette image ne peut pas être lue. Essayez un fichier JPEG ou PNG.'));
  const part = frame(image, canvas);
  if (type === 'image/jpeg') {
    pen.fillStyle = 'white'; // le JPEG n'a pas de transparence
    pen.fillRect(0, 0, canvas.width, canvas.height);
  }
  pen.imageSmoothingQuality = 'high';
  pen.drawImage(image, ...part, 0, 0, canvas.width, canvas.height);
  image.close();
  return new Promise((resolve, reject) =>
    canvas.toBlob((blob) => (blob ? resolve(blob) : reject(new PageError(t('L\'image n\'a pas pu être préparée.')))), type, 0.85),
  );
}
